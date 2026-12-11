"""Cortes conservadores com cobertura em amostras e conferência ASR."""

from collections import Counter
from dataclasses import asdict, dataclass
import json
import math
import re
import unicodedata

import numpy as np
from scipy.io import wavfile
from scipy.signal import resample_poly

from contracts import VERSION, read_json, require, sha256
from inspection import decode, originals


@dataclass(frozen=True)
class Word:
    text: str
    start: float
    end: float


def tokens(text):
    return re.findall(r"\w+", unicodedata.normalize("NFC", text.casefold()))


def to_asr(samples, source_rate, asr_rate):
    mono = samples.mean(axis=1, dtype=np.float32)
    divisor = math.gcd(source_rate, asr_rate)
    return resample_poly(mono, asr_rate // divisor, source_rate // divisor)


def valid_words(words, duration):
    return (bool(words) and all(math.isfinite(w.start) and math.isfinite(w.end)
                               and 0 <= w.start < w.end <= duration and tokens(w.text) for w in words)
            and all(left.end <= right.start for left, right in zip(words, words[1:])))


def speech_gaps(regions, settings):
    minimum = settings["silencio_minimo_ms"] / 1000
    return [(left[1], right[0]) for left, right in zip(regions, regions[1:]) if right[0] - left[1] >= minimum]


def cut_candidates(samples, rate, words, regions, settings):
    gaps = speech_gaps(regions, settings)
    window = max(1, round(rate * settings["janela_verificacao_ms"] / 1000))
    threshold = 10 ** (settings["rms_maximo_dbfs"] / 20)
    candidates = []
    for index, (left, right) in enumerate(zip(words, words[1:]), 1):
        punctuation = left.text.rstrip().endswith((".", "!", "?", "…"))
        if not punctuation and right.start - left.end < settings["silencio_minimo_ms"] / 1000:
            continue
        candidate = {"apos_palavra": index, "palavra_anterior": left.text, "palavra_seguinte": right.text,
                     "pausa_palavras_segundos": [left.end, right.start], "fim_frase": punctuation,
                     "status": "rejeitado", "motivo": "sem_pausa_vad_com_padding"}
        for start, end in gaps:
            low = max(start, left.end + settings["padding_fim_ms"] / 1000)
            high = min(end, right.start - settings["padding_inicio_ms"] / 1000)
            first, last = math.ceil(low * rate), math.floor(high * rate) - window
            if first > last:
                continue
            # Avaliar janelas não sobrepostas e também o extremo final do intervalo seguro.
            trials = [*range(first, last, window), last]
            rms, position = min((float(np.sqrt(np.mean(samples[i:i + window]**2))), i) for i in trials)
            candidate.update(rms=rms, pausa_vad_segundos=[start, end])
            if rms <= threshold:
                candidate.update(amostra=position + window // 2, status="elegivel", motivo=None)
                break
            candidate["motivo"] = "pausa_com_energia"
        candidates.append(candidate)
    return candidates


def pick_cuts(candidates, samples, rate, settings):
    minimum = settings["duracao_minima_segundos"] * rate
    ideal = settings["duracao_ideal_segundos"] * rate
    preferred_max = settings["duracao_maxima_preferencial_segundos"] * rate
    remaining = [row for row in candidates if row["status"] == "elegivel"]
    cuts = []
    previous = 0
    while remaining:
        eligible = [row for row in remaining if row["amostra"] - previous >= minimum
                    and samples - row["amostra"] >= minimum
                    and (row["fim_frase"] or samples - previous > preferred_max)]
        if not eligible:
            break
        choice = min(eligible, key=lambda row: (row["amostra"] - previous > preferred_max, not row["fim_frase"],
                                                 abs(row["amostra"] - previous - ideal)))
        choice.update(status="proposto", motivo=None)
        cuts.append(choice)
        previous = choice["amostra"]
        remaining = [row for row in remaining if row["amostra"] > previous]
    for row in candidates:
        if row["status"] == "elegivel":
            row.update(status="rejeitado", motivo="preferencia_linguistica_ou_duracao")
    return cuts


def segment(samples, rate, words, regions, transcribe_slice, settings):
    count = len(samples)
    full = [(0, count)]
    if not valid_words(words, count / rate):
        return full, [], [], "temporizacao_asr_ausente_ou_invalida"
    candidates = cut_candidates(samples, rate, words, regions, settings)
    cuts = pick_cuts(candidates, count, rate, settings)
    if not cuts:
        return full, candidates, [], "sem_corte_seguro"
    audio_edges = [0, *(row["amostra"] for row in cuts), count]
    word_edges = [0, *(row["apos_palavra"] for row in cuts), len(words)]
    spans = list(zip(audio_edges, audio_edges[1:]))
    checks = []
    for (start, end), (left, right) in zip(spans, zip(word_edges, word_edges[1:]), strict=True):
        expected = "".join(word.text for word in words[left:right]).strip()
        observed = transcribe_slice(samples[start:end]).strip()
        checks.append({"inicio_amostra": start, "fim_amostra": end, "referencia_asr": expected,
                       "asr_do_trecho": observed, "palavras_coincidem": tokens(expected) == tokens(observed)})
    accepted = all(check["palavras_coincidem"] for check in checks)
    for row in cuts:
        row.update(status="aceito" if accepted else "rejeitado",
                   motivo=None if accepted else "divergencia_na_retranscricao")
    return (spans if accepted else full), candidates, checks, None if accepted else "retranscricao_divergente"


def inventory_reports(baseline, inspection):
    execution = read_json(inspection / "execucao.json")
    report = inspection / "qualidade.json"
    require(execution.get("versao_contrato") == VERSION and execution.get("tipo") == "execucao-voz"
            and execution.get("etapa") == "inspecionar" and execution.get("status") == "concluida"
            and execution.get("artefatos", {}).get("qualidade.json") == sha256(report), "execução de inspeção íntegra")
    data = read_json(report)
    require(data.get("versao_contrato") == VERSION and data.get("tipo") == "inspecao-acustica-voz", "relatório de inspeção")
    rows = {row["arquivo"]: row for row in data["originais"]}
    expected = originals(baseline)
    require(len(rows) == len(expected) == len(data["originais"]) and all(
        path.as_posix() in rows and rows[path.as_posix()]["sha256_esperado"] == digest
        for path, digest in expected), "relatório corresponde aos originais")
    return expected, rows


def run(baseline, inspection, model_path, output, profile):
    from faster_whisper import WhisperModel
    from faster_whisper.vad import VadOptions, get_speech_timestamps

    paths, quality = inventory_reports(baseline, inspection)
    asr, settings = profile["asr"], profile["segmentacao"]
    model = WhisperModel(str(model_path), device=asr["dispositivo"], compute_type=asr["precisao"],
                         cpu_threads=asr["threads"], local_files_only=True)
    asr_rate = model.feature_extractor.sampling_rate
    vad = VadOptions(threshold=asr["vad_limiar"], min_silence_duration_ms=settings["silencio_minimo_ms"], speech_pad_ms=0)
    (output / "wavs").mkdir()

    def recognize(samples, rate, timed):
        segments, _ = model.transcribe(to_asr(samples, rate, asr_rate), language=asr["idioma"],
                                       beam_size=asr["beam_size"], temperature=asr["temperatura"],
                                       condition_on_previous_text=asr["condicionar_texto_anterior"],
                                       word_timestamps=timed, vad_filter=False)
        return list(segments)

    records = []
    for number, (path, digest) in enumerate(paths, 1):
        row = {"arquivo": path.as_posix(), "sha256_origem": digest, "trechos": [], "descartes": []}
        records.append(row)
        scan = quality[path.as_posix()]
        if scan["status"] == "bloqueado":
            row.update(status="bloqueado", motivo=scan["bloqueios"], cobertura="não mensurada")
            continue
        require(sha256(baseline / path) == digest, path.as_posix())
        samples, meta = decode(baseline / path, profile["inspecao"])
        rate, count = meta["taxa_hz"], len(samples)
        row.update(taxa_hz=rate, amostras_origem=count, canais=meta["canais"], cobertura="integral")
        if not samples.any():
            row.update(status="descartado", descartes=[{"inicio_amostra": 0, "fim_amostra": count,
                                                        "motivo": "silencio_digital_integral"}])
            continue
        vad_audio = to_asr(samples, rate, asr_rate)
        regions = [(window["start"] / asr_rate, window["end"] / asr_rate)
                   for window in get_speech_timestamps(vad_audio, vad_options=vad, sampling_rate=asr_rate)]
        original = recognize(samples, rate, timed=True)
        words = [Word(word.word, word.start, word.end) for region in original for word in (region.words or [])]
        spans, candidates, checks, fallback = segment(
            samples, rate, words, regions,
            lambda clip: "".join(s.text for s in recognize(clip, rate, timed=False)), settings)
        row.update(status="inteiro" if fallback else "segmentado", motivo=fallback,
                   regioes_vad_segundos=regions, candidatos=candidates, verificacoes=checks,
                   asr_origem="".join(s.text for s in original).strip(), palavras_asr=[asdict(w) for w in words])
        require(spans[0][0] == 0 and spans[-1][1] == count
                and all(start < end for start, end in spans)
                and all(left[1] == right[0] for left, right in zip(spans, spans[1:])), path.as_posix())
        for part, (start, end) in enumerate(spans, 1):
            name = f"wavs/original_{number:02d}_{part:02d}.wav"
            target = output / name
            wavfile.write(target, rate, samples[start:end])
            row["trechos"].append({"arquivo": name, "inicio_amostra": start, "fim_amostra": end,
                                   "sha256": sha256(target)})
        print(f"{number}/{len(paths)} {row['status']} {len(spans)}", flush=True)

    counts = Counter(candidate["status"] for row in records for candidate in row.get("candidatos", []))
    summary = {"originais": len(records), "status": dict(Counter(row["status"] for row in records)),
               "trechos": sum(len(row["trechos"]) for row in records), "cortes": dict(counts),
               "intervalos_descartados": sum(len(row["descartes"]) for row in records),
               "segundos_descartados": sum((interval["fim_amostra"] - interval["inicio_amostra"]) / row["taxa_hz"]
                                           for row in records for interval in row["descartes"])}
    report = {"versao_contrato": VERSION, "tipo": "segmentacao-voz", "resumo": summary, "originais": records,
              "vad": {"motor": "silero-faster-whisper", "taxa_hz": asr_rate, "limiar": asr["vad_limiar"],
                      "silencio_minimo_ms": settings["silencio_minimo_ms"], "padding_vad_ms": 0},
              "verificacao": "Igualdade lexical ASR antes/depois, por trecho. Não equivale a revisão humana ou alinhamento fonético.",
              "formato_trechos": "WAV float32 com taxa e canais do original decodificado"}
    (output / "segmentacao.json").write_text(json.dumps(report, ensure_ascii=False, indent=2, allow_nan=False) + "\n",
                                           encoding="utf-8")
    return summary
