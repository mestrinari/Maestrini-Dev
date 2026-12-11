"""Alinhamento forçado monotônico com emissões CTC para português."""

from collections import Counter
import csv
from difflib import SequenceMatcher
import json
import math
from pathlib import Path

import numpy as np
from scipy.io import wavfile

from consensus import normalize
from contracts import VERSION, read_json, require, sha256
from segmentation import to_asr
from transcription import read_segmentation, verified_audio


def ctc_path(log_probs, tokens, blank):
    """Viterbi na sequência fixa, com blank obrigatório entre símbolos repetidos."""
    if not tokens or not len(log_probs):
        return None
    states = np.full(len(tokens) * 2 + 1, blank, dtype=np.int32)
    states[1::2] = tokens
    skip = np.zeros(len(states), dtype=bool)
    skip[2:] = (states[2:] != blank) & (states[2:] != states[:-2])
    scores = np.full(len(states), -np.inf)
    scores[0] = 0
    history = np.empty((len(log_probs), len(states)), dtype=np.int8)
    for frame, emission in enumerate(log_probs):
        alternatives = np.vstack((scores, np.r_[-np.inf, scores[:-1]],
                                  np.where(skip, np.r_[-np.inf, -np.inf, scores[:-2]], -np.inf)))
        choice = alternatives.argmax(axis=0)
        scores = alternatives[choice, np.arange(len(states))] + emission[states]
        history[frame] = choice
    state = len(states) - (1 if scores[-1] >= scores[-2] else 2)
    if not math.isfinite(scores[state]):
        return None
    path = np.empty(len(log_probs), dtype=np.int32)
    for frame in range(len(log_probs) - 1, -1, -1):
        path[frame] = state
        state -= int(history[frame, state])
    return path


def greedy_words(log_probs, reverse, blank, delimiter):
    labels = log_probs.argmax(axis=1)
    edges = np.r_[0, np.flatnonzero(np.diff(labels)) + 1, len(labels)]
    words = []
    current = []
    for start, end in zip(edges[:-1], edges[1:]):
        label = labels[start]
        if label == blank:
            continue
        if label == delimiter:
            if current:
                words.append(("".join(char for char, _, _ in current), current[0][1], current[-1][2]))
                current = []
        else:
            current.append((reverse.get(label, "�"), int(start), int(end)))
    if current:
        words.append(("".join(char for char, _, _ in current), current[0][1], current[-1][2]))
    return words


def align_text(log_probs, text, vocabulary, blank, stride, offset, duration, settings):
    words = normalize(text).split()
    delimiter = vocabulary["|"]
    tokens, groups = [], []
    for word in words:
        if any(char not in vocabulary or vocabulary[char] == blank for char in word):
            groups.append(None)
            continue
        if tokens:
            tokens.append(delimiter)
        start = len(tokens)
        tokens.extend(vocabulary[char] for char in word)
        groups.append(range(start, len(tokens)))

    def frame_seconds(frame):
        return min(duration, max(0.0, frame * stride + offset))

    reverse = {value: key for key, value in vocabulary.items()}
    greedy = greedy_words(log_probs, reverse, blank, delimiter) if len(log_probs) else []
    greedy_text = [normalize(word) for word, _, _ in greedy]
    matching = SequenceMatcher(None, words, greedy_text, autojunk=False).get_matching_blocks()
    supported = {i for block in matching for i in range(block.a, block.a + block.size)}
    supported_greedy = {i for block in matching for i in range(block.b, block.b + block.size)}
    unmatched = [{"palavra_ctc": word, "inicio_segundos": frame_seconds(start), "fim_segundos": frame_seconds(end)}
                 for index, (word, start, end) in enumerate(greedy) if index not in supported_greedy]
    path = ctc_path(log_probs, tokens, blank)
    results = []
    previous_end = 0.0
    for index, (word, group) in enumerate(zip(words, groups, strict=True)):
        result = {"palavra": word, "inicio_segundos": None, "fim_segundos": None, "confidence": None,
                  "status": "sem_alinhamento", "motivo": "simbolo_fora_vocabulario" if group is None else "caminho_ctc_impossivel"}
        results.append(result)
        if group is None or path is None:
            continue
        frames = [np.flatnonzero(path == 2 * token + 1) for token in group]
        start, end = frame_seconds(frames[0][0]), frame_seconds(frames[-1][-1] + 1)
        score = math.exp(float(np.mean([log_probs[indices, tokens[token]].max()
                                       for token, indices in zip(group, frames, strict=True)])))
        result.update(intervalo_proposto_segundos=[start, end], confidence=score,
                      apoio_lexical_ctc=index in supported)
        if not previous_end <= start < end <= duration or (end - start) * 1000 + 1e-8 < settings["duracao_minima_palavra_ms"]:
            result["motivo"] = "limites_invalidos"
        elif score < settings["confianca_minima"] or (index not in supported and score < settings["confianca_sem_apoio_ctc"]):
            result["motivo"] = "baixa_evidencia_ctc"
        else:
            result.update(inicio_segundos=start, fim_segundos=end, status="alinhado", motivo=None)
            previous_end = end
    missing = [row["palavra"] for row in results if row["status"] == "sem_alinhamento"]
    aligned = [row for row in results if row["status"] == "alinhado"]
    status = "sem_alinhamento" if not aligned else "parcial" if missing or unmatched else "alinhado"
    gaps = []
    cursor = 0.0
    for row in aligned:
        if cursor < row["inicio_segundos"]:
            gaps.append([cursor, row["inicio_segundos"]])
        cursor = row["fim_segundos"]
    if cursor < duration:
        gaps.append([cursor, duration])
    return {"status": status, "palavras": results, "palavras_sem_alinhamento": missing,
            "ctc_sem_correspondencia": unmatched, "intervalos_sem_palavra_confirmada_segundos": gaps,
            "confidence": sum(row["confidence"] for row in aligned) / len(aligned) if aligned else None}


def read_transcription(folder):
    execution = read_json(folder / "execucao.json")
    require(execution.get("versao_contrato") == VERSION and execution.get("tipo") == "execucao-voz"
            and execution.get("etapa") == "transcrever" and execution.get("status") == "concluida", "execução ASR concluída")
    for name in ("transcricao.json", "asr-bruto.jsonl"):
        require(execution.get("artefatos", {}).get(name) == sha256(folder / name), name)
    report = read_json(folder / "transcricao.json")
    require(report.get("versao_contrato") == VERSION and report.get("tipo") == "consenso-transcricao-voz",
            "contrato de transcrição")
    raw = {}
    with (folder / "asr-bruto.jsonl").open(encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            key = (row["trecho"], row["passe"])
            require(key not in raw, "passe ASR duplicado")
            raw[key] = row["text"]
    return execution, report, raw


class Wav2VecCTC:
    def __init__(self, snapshot, settings):
        import torch
        from transformers import Wav2Vec2FeatureExtractor, Wav2Vec2ForCTC

        self.torch = torch
        torch.set_num_threads(settings["threads"])
        self.extractor = Wav2Vec2FeatureExtractor.from_pretrained(snapshot, local_files_only=True)
        self.model = Wav2Vec2ForCTC.from_pretrained(snapshot, local_files_only=True, use_safetensors=True).eval()
        self.rate = self.extractor.sampling_rate
        self.vocabulary = read_json(snapshot / "vocab.json")
        self.blank = self.model.config.pad_token_id
        require("|" in self.vocabulary and self.blank in self.vocabulary.values(), "vocabulário CTC")
        step, receptive = 1, 1
        for kernel, stride in zip(self.model.config.conv_kernel, self.model.config.conv_stride, strict=True):
            receptive += (kernel - 1) * step
            step *= stride
        self.stride, self.offset = step / self.rate, (receptive - step) / (2 * self.rate)

    def emissions(self, samples, source_rate):
        mono = to_asr(samples.reshape(len(samples), -1), source_rate, self.rate)
        require(len(mono) > 0 and np.isfinite(mono).all(), "PCM finito")
        with self.torch.inference_mode():
            features = self.extractor(mono, sampling_rate=self.rate, return_tensors="pt")
            return self.model(**features).logits[0].log_softmax(dim=-1).numpy()


def run(segmented, transcribed, snapshot, output, profile):
    manifest, hashes = read_segmentation(segmented)
    source_run, report, raw = read_transcription(transcribed)
    require(source_run.get("entradas", {}).get("segmentacao", {}).get("sha256") == sha256(segmented / "segmentacao.json"),
            "transcrição pertence à segmentação informada")
    pieces = {piece["arquivo"]: (source, piece) for source in manifest["originais"] for piece in source["trechos"]}
    require(len(report["trechos"]) == len(pieces)
            and {row["trecho"] for row in report["trechos"]} == pieces.keys()
            and set(raw) == {(name, label) for name in pieces for label in ("a", "b")}, "cobertura dos WAVs e passes ASR")
    settings = profile["alinhamento"]
    model = Wav2VecCTC(snapshot, settings)
    rows = []
    for index, item in enumerate(report["trechos"], 1):
        name = item["trecho"]
        source, piece = pieces[name]
        audio = verified_audio(segmented, piece, hashes)
        rate, samples = wavfile.read(audio)
        require(samples.dtype == np.float32 and rate == source["taxa_hz"]
                and len(samples) == piece["fim_amostra"] - piece["inicio_amostra"], name)
        emissions = model.emissions(samples, rate)
        hypotheses = {"training_text": item["training_text"]} if item["training_text"] else {"a": raw[name, "a"]}
        if not item["training_text"] and normalize(raw[name, "a"]) != normalize(raw[name, "b"]):
            hypotheses["b"] = raw[name, "b"]
        results = {label: {"texto": text, **align_text(emissions, text, model.vocabulary, model.blank,
                   model.stride, model.offset, len(samples) / rate, settings)} for label, text in hypotheses.items()}
        rows.append({"trecho": name, "origem": source["arquivo"], "offset_origem_segundos": piece["inicio_amostra"] / rate,
                     "duracao_segundos": len(samples) / rate, "status_transcricao": item["status"],
                     "principal": next(iter(results)), "hipoteses": results})
        print(f"{index}/{len(pieces)} {name}: {next(iter(results.values()))['status']}", flush=True)

    main = [row["hipoteses"][row["principal"]] for row in rows]
    summary = {"trechos": len(rows), "status": dict(Counter(row["status"] for row in main)),
               "hipoteses_alternativas": sum("b" in row["hipoteses"] for row in rows),
               "palavras_sem_alinhamento": sum(len(row["palavras_sem_alinhamento"]) for row in main)}
    result = {"versao_contrato": VERSION, "tipo": "alinhamento-forcado-voz", "resumo": summary,
              "motor": settings["motor"], "sha256_modelo": sha256(snapshot / "model.safetensors"),
              "metodo": "Viterbi CTC no texto fixo. Confiança heurística por caracteres com apoio da leitura CTC livre.",
              "unidade_tempo": "segundos relativos ao trecho", "trechos": rows}
    (output / "alinhamento.json").write_text(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                            encoding="utf-8")
    with (output / "palavras.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "hipotese", "palavra", "inicio_segundos", "fim_segundos", "confidence", "status", "motivo"))
        for row in rows:
            for label, hypothesis in row["hipoteses"].items():
                for word in hypothesis["palavras"]:
                    writer.writerow((row["trecho"], label, *(word[key] for key in
                                    ("palavra", "inicio_segundos", "fim_segundos", "confidence", "status", "motivo"))))
    return summary
