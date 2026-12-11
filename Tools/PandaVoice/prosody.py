"""Prosódia, ritmo e similaridade vocal no corpus segmentado."""

from collections import Counter
import csv
import json
import math
from pathlib import Path
import re

import numpy as np
from scipy.io import wavfile

from contracts import VERSION, read_json, require, sha256
from inspection import dbfs, frame_levels
from segmentation import to_asr
from transcription import read_segmentation, verified_audio


SPEECH_RATE = 16000
OUTLIER_SCALES = {"f0_mediana_semitons": 1.0, "energia_ativa_dbfs": 2.0,
                  "palavras_por_segundo": 0.25, "proporcao_pausas_internas": 0.04,
                  "similaridade_vocal": 0.03}


def pause_intervals(active, step, duration, minimum):
    if not active.any():
        return []
    edges = np.flatnonzero(np.diff(np.r_[False, ~active, False]))
    result = []
    for start, end in zip(edges[::2], edges[1::2]):
        first = int(start) * step
        last = duration if end == len(active) else int(end) * step
        if last - first + 1e-9 >= minimum:
            kind = "inicio" if start == 0 else "fim" if end == len(active) else "interna"
            result.append({"inicio_segundos": first, "fim_segundos": last, "tipo": kind})
    return result


def acoustics(samples, rate, options):
    levels, step = frame_levels(samples, rate, options)
    full = round(step * rate) * len(levels)
    if full < len(samples):
        tail = np.sqrt(np.mean(samples[full:]**2, axis=0, dtype=np.float64))
        levels = np.vstack((levels, tail))
    active = levels.max(axis=1) > 10 ** (options["silencio_dbfs"] / 20)
    durations = np.minimum(step, len(samples) / rate - np.arange(len(levels)) * step)
    active_seconds = float(durations[active].sum())
    active_power = np.mean(levels[active]**2, axis=1)
    full_rms = float(np.sqrt(np.mean(samples**2, dtype=np.float64)))
    active_rms = float(np.sqrt(np.average(active_power, weights=durations[active]))) if active_seconds else 0
    pauses = pause_intervals(active, step, len(samples) / rate, options["pausa_minima_ms"] / 1000)
    return {"rms_dbfs": dbfs(full_rms), "rms_ativo_dbfs": dbfs(active_rms),
            "pico_dbfs": dbfs(float(np.max(np.abs(samples)))), "segundos_ativos": active_seconds,
            "pausas": pauses, "segundos_pausas_internas": sum(p["fim_segundos"] - p["inicio_segundos"]
                                                           for p in pauses if p["tipo"] == "interna")}, active, step


def pitch_summary(times, pitches, confidence, active, step, duration, options):
    finite = np.isfinite(times) & np.isfinite(pitches) & np.isfinite(confidence)
    times, pitches, confidence = times[finite], pitches[finite], confidence[finite]
    inside = (times >= 0) & (times < duration)
    times, pitches, confidence = times[inside], pitches[inside], confidence[inside]
    frame_indices = np.minimum((times / step).astype(int), len(active) - 1)
    keep = ((pitches >= options["f0_min_hz"]) & (pitches <= options["f0_max_hz"])
            & (confidence >= options["confianca_f0"]) & active[frame_indices])
    kept = pitches[keep]
    summary = {"proporcao_vozeada": float(keep.mean()) if len(keep) else None, "mediana_hz": None,
               "p10_hz": None, "p90_hz": None, "desvio_hz": None, "confianca_media": None,
               "contorno": [[float(t), float(hz), float(score)]
                            for t, hz, score in zip(times[keep], kept, confidence[keep], strict=True)]}
    if len(kept):
        low, median, high = np.percentile(kept, (10, 50, 90))
        summary.update(mediana_hz=float(median), p10_hz=float(low), p90_hz=float(high),
                       desvio_hz=float(kept.std()), confianca_media=float(confidence[keep].mean()))
    return summary


def rhythm(hypothesis, duration, active_seconds, minimum):
    words = hypothesis["palavras"]
    confirmed = sum(word["status"] == "alinhado" for word in words)
    coverage = confirmed / len(words) if words else None
    reliable = coverage is not None and coverage >= minimum
    return {"palavras_texto": len(words), "palavras_alinhadas": confirmed, "cobertura": coverage,
            "palavras_por_segundo": len(words) / duration if reliable else None,
            "palavras_por_segundo_ativo": len(words) / active_seconds if reliable and active_seconds else None}


def unit(vector):
    norm = float(np.linalg.norm(vector))
    require(norm > 0 and np.isfinite(norm), "embedding finito e não nulo")
    return vector / norm


def speaker_scores(rows, embeddings, sources):
    prototypes = {source: unit(np.mean([embeddings[row["trecho"]] for row in rows
                                        if row["numero_origem"] == source and row["trecho"] in embeddings], axis=0))
                  for source in sources}
    for row in rows:
        vector = embeddings.get(row["trecho"])
        if vector is None:
            continue
        others = [proto for source, proto in prototypes.items() if source != row["numero_origem"]]
        centroid = unit(np.mean(others, axis=0))
        similarity = float(np.clip(np.dot(vector, centroid), -1, 1))
        row["identidade"].update(similaridade_cosseno=similarity, referencias=len(others))
        row["indicadores"]["similaridade_vocal"] = similarity


def outliers(rows, threshold):
    statistics = {}
    for metric, minimum in OUTLIER_SCALES.items():
        grouped = {}
        for row in rows:
            value = row["indicadores"][metric]
            if value is not None:
                grouped.setdefault(row["origem"], []).append(value)
        if len(grouped) < 3:
            continue
        reference = [float(np.median(values)) for values in grouped.values()]
        median = float(np.median(reference))
        scale = max(minimum, 1.4826 * float(np.median(np.abs(np.array(reference) - median))))
        statistics[metric] = {"mediana": median, "escala_mad": scale, "origens": len(reference)}
        for row in rows:
            value = row["indicadores"][metric]
            if value is None:
                continue
            score = (value - median) / scale
            if score < -threshold or (metric != "similaridade_vocal" and score > threshold):
                row["alertas"].append({"indicador": metric, "valor": value, "desvio_robusto": score})
    return statistics


def read_alignment(folder):
    run = read_json(folder / "execucao.json")
    report = folder / "alinhamento.json"
    require(run.get("versao_contrato") == VERSION and run.get("tipo") == "execucao-voz"
            and run.get("etapa") == "alinhar" and run.get("status") == "concluida"
            and run.get("artefatos", {}).get(report.name) == sha256(report), "execução de alinhamento íntegra")
    data = read_json(report)
    require(data.get("versao_contrato") == VERSION and data.get("tipo") == "alinhamento-forcado-voz",
            "contrato do alinhamento")
    return run, data


def run(segmented, aligned, speaker_model, output, profile):
    from sherpa_onnx import SpeakerEmbeddingExtractor, SpeakerEmbeddingExtractorConfig
    from swift_f0 import SwiftF0

    options = profile["prosodia"]
    manifest, hashes = read_segmentation(segmented)
    execution, alignment = read_alignment(aligned)
    require(execution["entradas"]["segmentacao"]["sha256"] == sha256(segmented / "segmentacao.json"),
            "alinhamento pertence à segmentação informada")
    pieces = {piece["arquivo"]: (source, piece) for source in manifest["originais"] for piece in source["trechos"]}
    require(len(alignment["trechos"]) == len(pieces)
            and {item["trecho"] for item in alignment["trechos"]} == pieces.keys(), "cobertura do alinhamento")
    pitch_detector = SwiftF0(threads=options["threads"], spin=False)
    speaker = SpeakerEmbeddingExtractor(SpeakerEmbeddingExtractorConfig(
        model=str(speaker_model), num_threads=options["threads"], provider="cpu"))
    rows, embeddings = [], {}
    reference = set(options["origens_referencia"])
    for item in alignment["trechos"]:
        name = item["trecho"]
        source, piece = pieces[name]
        audio = verified_audio(segmented, piece, hashes)
        rate, pcm = wavfile.read(audio)
        require(pcm.dtype == np.float32 and rate == source["taxa_hz"] and np.isfinite(pcm).all()
                and len(pcm) == piece["fim_amostra"] - piece["inicio_amostra"], name)
        samples = pcm.reshape(len(pcm), -1)
        duration = len(samples) / rate
        energy, active, step = acoustics(samples, rate, options)
        wave16 = to_asr(samples, rate, SPEECH_RATE)
        if active.any():
            estimate = pitch_detector.detect(wave16, SPEECH_RATE)
            pitch = pitch_summary(estimate.timestamps, estimate.pitch_hz, estimate.confidence, active, step, duration, options)
        else:
            empty = np.array([])
            pitch = pitch_summary(empty, empty, empty, active, step, duration, options)
        pace = rhythm(item["hipoteses"][item["principal"]], duration,
                      energy["segundos_ativos"], options["cobertura_minima_ritmo"])
        match = re.match(r"(\d+)\.", Path(source["arquivo"]).name)
        number = int(match[1]) if match else None
        identity = {"status": "fala_ativa_insuficiente", "similaridade_cosseno": None}
        if energy["segundos_ativos"] >= options["fala_minima_embedding_segundos"]:
            stream = speaker.create_stream()
            stream.accept_waveform(SPEECH_RATE, wave16)
            stream.input_finished()
            if speaker.is_ready(stream):
                embeddings[name] = unit(np.asarray(speaker.compute(stream), dtype=np.float64))
                identity["status"] = "medida"
            else:
                identity["status"] = "extrator_sem_amostras_suficientes"
        indicators = {
            "f0_mediana_semitons": 12 * math.log2(pitch["mediana_hz"]) if pitch["mediana_hz"] else None,
            "energia_ativa_dbfs": energy["rms_ativo_dbfs"], "palavras_por_segundo": pace["palavras_por_segundo"],
            "proporcao_pausas_internas": energy["segundos_pausas_internas"] / duration,
            "similaridade_vocal": None,
        }
        rows.append({"trecho": name, "origem": source["arquivo"], "numero_origem": number,
                     "duracao_segundos": duration, "offset_origem_segundos": piece["inicio_amostra"] / rate,
                     "f0": pitch, "energia_pausas": energy, "ritmo": pace, "identidade": identity,
                     "indicadores": indicators, "alertas": []})
    found = {row["numero_origem"] for row in rows if row["trecho"] in embeddings}
    require(reference <= found, "origens de referência com embedding disponível")
    speaker_scores(rows, embeddings, sorted(reference))
    stats = outliers(rows, options["limiar_outlier_mad"])
    summary = {"trechos": len(rows), "com_f0": sum(row["f0"]["mediana_hz"] is not None for row in rows),
               "com_ritmo": sum(row["ritmo"]["palavras_por_segundo"] is not None for row in rows),
               "com_identidade": len(embeddings), "trechos_com_alerta": sum(bool(row["alertas"]) for row in rows),
               "alertas": dict(Counter(flag["indicador"] for row in rows for flag in row["alertas"]))}
    result = {"versao_contrato": VERSION, "tipo": "prosodia-identidade-voz", "resumo": summary,
              "referencia_identidade": {"origens": sorted(reference), "sha256_modelo": sha256(speaker_model)},
              "desvios_por_origem": stats, "contorno_f0_colunas": ["tempo_segundos", "hz", "confianca"],
              "trechos": rows}
    (output / "prosodia.json").write_text(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                         encoding="utf-8")
    with (output / "prosodia.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "origem", "duracao_segundos", "f0_mediana_hz", "rms_ativo_dbfs",
                         "palavras_por_segundo", "cobertura_ritmo", "pausas_internas_segundos",
                         "similaridade_cosseno", "alertas"))
        for row in rows:
            writer.writerow((row["trecho"], row["origem"], row["duracao_segundos"], row["f0"]["mediana_hz"],
                             row["energia_pausas"]["rms_ativo_dbfs"], row["ritmo"]["palavras_por_segundo"],
                             row["ritmo"]["cobertura"], row["energia_pausas"]["segundos_pausas_internas"],
                             row["identidade"]["similaridade_cosseno"],
                             ", ".join(flag["indicador"] for flag in row["alertas"])))
    return summary
