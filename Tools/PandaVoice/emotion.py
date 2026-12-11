"""Classificação acústica provisória, estilos prosódicos e fila de escuta."""

from collections import Counter
import csv
import json
import math
from pathlib import Path
import re
import unicodedata

import numpy as np
from scipy.io import wavfile

from contracts import VERSION, read_json, require, sha256
from segmentation import to_asr
from transcription import read_segmentation, verified_audio


LABELS = {"angry": "raiva", "calm": "neutro_calmo", "disgust": "repulsa", "fearful": "medo",
          "happy": "alegria", "sad": "tristeza", "surprised": "surpresa"}
TITLE_EMOTIONS = {"raiva": r"raiva|furia", "repulsa": r"nojo|repulsa", "medo": r"panico|apavorad[oa]",
                  "alegria": r"alegria|euforia|entusiasmo", "tristeza": r"tristeza|choro|condolencias",
                  "surpresa": r"surpresa|susto", "neutro_calmo": r"calma|serena|relaxante"}
TITLE_STYLES = {"sussurro": r"sussurro", "grito": r"grito", "risada": r"risada",
                "ironia": r"ironi\w*|sarcasmo", "ofego": r"ofego|ofegante", "plateia": r"plateia",
                "pausa_longa": r"pausa longa", "bocejo": r"bocejo", "pigarro": r"pigarro"}


def title_hints(origin):
    title = Path(origin).stem
    words = "".join(ch for ch in unicodedata.normalize("NFD", title.casefold())
                    if not unicodedata.combining(ch))
    emotions = [label for label, pattern in TITLE_EMOTIONS.items() if re.search(r"\b(?:" + pattern + r")\b", words)]
    styles = [label for label, pattern in TITLE_STYLES.items() if re.search(r"\b(?:" + pattern + r")\b", words)]
    transition = len(emotions) > 1 or bool(re.search(r"\btransicao\b|^\d*\.?\s*d[ao] .+ [aà]o? ", words))
    return {"rotulo_origem": title, "emocoes_compativeis": emotions, "estilos_indicados": styles,
            "transicao_indicada": transition}


def acoustic_styles(indicators, statistics, threshold):
    styles = []
    rules = {
        "energia_ativa_dbfs": ("suave", "projetado"),
        "palavras_por_segundo": ("cadenciado", "acelerado"),
        "proporcao_pausas_internas": (None, "pausado"),
        "f0_mediana_semitons": ("registro_grave", "registro_agudo"),
    }
    for metric, (low, high) in rules.items():
        value, reference = indicators.get(metric), statistics.get(metric)
        if value is None or not reference:
            continue
        deviation = (value - reference["mediana"]) / reference["escala_mad"]
        label = low if deviation <= -threshold else high if deviation >= threshold else None
        if label:
            styles.append({"estilo": label, "indicador": metric, "desvio_robusto": deviation})
    return styles


def summarize(windows, hints, options):
    accepted = [row for row in windows if row.get("escores")]
    reasons = []
    if len(accepted) < len(windows):
        reasons.append("janela_sem_evidencia_suficiente")
    if hints["transicao_indicada"]:
        reasons.append("transicao_indicada_na_origem")
    if not accepted:
        return {"status": "revisao", "emocao_sugerida": None, "escores": {}, "margem": None,
                "motivos_revisao": reasons or ["sem_janelas_classificadas"]}
    seconds = [row["fim_segundos"] - row["inicio_segundos"] for row in accepted]
    scores = {label: sum(row["escores"][label] * duration
                         for row, duration in zip(accepted, seconds, strict=True)) / sum(seconds)
              for label in accepted[0]["escores"]}
    first, second = sorted(scores, key=lambda label: (-scores[label], label))[:2]
    margin = scores[first] - scores[second]
    if scores[first] < options["escore_minimo"]:
        reasons.append("escore_acustico_baixo")
    if margin < options["margem_minima"]:
        reasons.append("classes_proximas")
    strong_labels = {row["classe"] for row in accepted if row["escores"][row["classe"]] >= options["escore_transicao"]}
    if len(strong_labels) > 1:
        reasons.append("mudanca_entre_janelas")
    if hints["emocoes_compativeis"] and first not in hints["emocoes_compativeis"]:
        reasons.append("diverge_da_indicacao_da_origem")
    return {"status": "revisao" if reasons else "sugestao_consistente", "emocao_sugerida": first,
            "escores": scores, "margem": margin, "motivos_revisao": reasons}


def classify_windows(mono, rate, predict, options):
    count = max(1, math.ceil(len(mono) / (rate * options["janela_maxima_segundos"])))
    edges = [len(mono) * index // count for index in range(count + 1)]
    windows = []
    for start, end in zip(edges, edges[1:]):
        window = {"inicio_segundos": start / rate, "fim_segundos": end / rate}
        pcm = mono[start:end]
        if len(pcm) < rate * options["duracao_minima_segundos"]:
            window["motivo"] = "duracao_insuficiente"
        elif float(np.sqrt(np.mean(pcm**2, dtype=np.float64))) < 10 ** (options["rms_minimo_dbfs"] / 20):
            window["motivo"] = "energia_insuficiente"
        else:
            scores = predict(pcm)
            window.update(escores=scores, classe=max(scores, key=scores.get))
        windows.append(window)
    return windows


def flag_dominant_class(rows, threshold):
    counts = Counter(row["emocao_sugerida"] for row in rows if row["emocao_sugerida"] is not None)
    if not counts:
        return None
    (label, count), = counts.most_common(1)
    fraction = count / sum(counts.values())
    if fraction <= threshold:
        return None
    for row in rows:
        if row["emocao_sugerida"] == label and label not in row["indicacao_da_origem"]["emocoes_compativeis"]:
            row["motivos_revisao"].append("classe_dominante_sem_apoio_da_origem")
            row["status"] = "revisao"
    return {"classe": label, "fracao": fraction, "limiar": threshold}


class EmotionModel:
    def __init__(self, snapshot, threads):
        import torch
        from transformers import Wav2Vec2FeatureExtractor, Wav2Vec2ForSequenceClassification

        self.torch = torch
        torch.set_num_threads(threads)
        self.extractor = Wav2Vec2FeatureExtractor.from_pretrained(snapshot, local_files_only=True)
        self.model = Wav2Vec2ForSequenceClassification.from_pretrained(
            snapshot, local_files_only=True, use_safetensors=True).eval()
        configured = self.model.config.id2label
        require(set(configured) == set(range(len(LABELS))) and set(configured.values()) == LABELS.keys(), "classes vocais")
        self.labels = [LABELS[configured[index]] for index in range(len(LABELS))]
        self.rate = self.extractor.sampling_rate
        require(self.rate == 16000, "taxa do classificador emocional")

    def predict(self, wave16):
        with self.torch.inference_mode():
            inputs = self.extractor(wave16, sampling_rate=self.rate, return_tensors="pt")
            scores = self.model(**inputs).logits.softmax(dim=-1)[0].tolist()
        require(all(math.isfinite(score) for score in scores), "escores emocionais finitos")
        return dict(zip(self.labels, scores, strict=True))


def run(segmented, prosody, snapshot, output, profile):
    manifest, hashes = read_segmentation(segmented)
    execution = read_json(prosody / "execucao.json")
    report_path = prosody / "prosodia.json"
    require(execution.get("versao_contrato") == VERSION and execution.get("tipo") == "execucao-voz"
            and execution.get("etapa") == "analisar-prosodia" and execution.get("status") == "concluida"
            and execution.get("artefatos", {}).get(report_path.name) == sha256(report_path)
            and execution["entradas"]["segmentacao"]["sha256"] == sha256(segmented / "segmentacao.json"),
            "prosódia íntegra da segmentação informada")
    report = read_json(report_path)
    require(report.get("versao_contrato") == VERSION and report.get("tipo") == "prosodia-identidade-voz", "contrato de prosódia")
    pieces = {piece["arquivo"]: (source, piece) for source in manifest["originais"] for piece in source["trechos"]}
    require(len(report["trechos"]) == len(pieces)
            and {item["trecho"] for item in report["trechos"]} == pieces.keys(), "cobertura de prosódia")
    options = profile["emocao"]
    engine = EmotionModel(snapshot, options["threads"])
    rows = []
    for index, item in enumerate(report["trechos"], 1):
        name = item["trecho"]
        source, piece = pieces[name]
        rate, pcm = wavfile.read(verified_audio(segmented, piece, hashes))
        require(pcm.dtype == np.float32 and np.isfinite(pcm).all() and rate == source["taxa_hz"]
                and len(pcm) == piece["fim_amostra"] - piece["inicio_amostra"], name)
        windows = classify_windows(to_asr(pcm.reshape(len(pcm), -1), rate, engine.rate),
                                   engine.rate, engine.predict, options)
        hints = title_hints(source["arquivo"])
        decision = summarize(windows, hints, options)
        styles = acoustic_styles(item["indicadores"], report["desvios_por_origem"], options["desvio_estilo"])
        rows.append({"trecho": name, "origem": source["arquivo"], "duracao_segundos": len(pcm) / rate,
                     "offset_origem_segundos": piece["inicio_amostra"] / rate,
                     "indicacao_da_origem": hints, "estilos_prosodicos": styles,
                     "janelas": windows, **decision})
        if index % 10 == 0 or index == len(pieces):
            print(f"{index}/{len(pieces)} trechos", flush=True)
    dominant = flag_dominant_class(rows, options["fracao_classe_dominante"])
    summary = {"trechos": len(rows), "status": dict(Counter(row["status"] for row in rows)),
               "concentracao_da_classe_dominante": dominant,
               "emocoes_sugeridas": dict(Counter(row["emocao_sugerida"] or "indeterminada" for row in rows)),
               "motivos_revisao": dict(Counter(reason for row in rows for reason in row["motivos_revisao"])),
               "estilos_prosodicos": dict(Counter(style["estilo"] for row in rows for style in row["estilos_prosodicos"]))}
    result = {"versao_contrato": VERSION, "tipo": "classificacao-emocional-voz", "resumo": summary,
              "modelo_sha256": sha256(snapshot / "model.safetensors"),
              "metodo": "Média dos escores por janela ponderada pela duração. Modelo treinado em inglês, triagem sem calibração em pt-BR.",
              "trechos": rows}
    (output / "emocao.json").write_text(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                       encoding="utf-8")
    with (output / "revisao-emocional.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "origem", "status", "emocao_sugerida", "escore", "margem",
                         "estilos_prosodicos", "estilos_indicados_na_origem", "motivos_revisao"))
        for row in rows:
            writer.writerow((row["trecho"], row["origem"], row["status"], row["emocao_sugerida"],
                             row["escores"].get(row["emocao_sugerida"]), row["margem"],
                             ", ".join(style["estilo"] for style in row["estilos_prosodicos"]),
                             ", ".join(row["indicacao_da_origem"]["estilos_indicados"]),
                             ", ".join(row["motivos_revisao"])))
    return summary
