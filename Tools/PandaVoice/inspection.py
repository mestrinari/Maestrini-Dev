"""Medições acústicas nos originais congelados, sem transformação persistida."""

from collections import Counter
import csv
import json
import math
from pathlib import Path
import re
import subprocess

import numpy as np

from contracts import VERSION, read_json, require, sha256


MAX_PCM_BYTES = 128 * 1024 * 1024
PCM_DEPTHS = (16, 24)


def number(value):
    try:
        result = float(value)
    except (TypeError, ValueError):
        return None
    return result if math.isfinite(result) else None


def dbfs(amplitude):
    return 20 * math.log10(amplitude) if amplitude > 0 else None


def command(arguments, timeout):
    return subprocess.run(arguments, capture_output=True, timeout=timeout, check=True)


def originals(baseline):
    inventory = read_json(baseline / "inventario.json")
    rows = []
    for relative, entry in sorted(inventory["files_copied"].items()):
        path = Path(relative)
        if len(path.parts) == 2 and path.parts[0] == "originais" and path.suffix.lower() in {".mp3", ".wav"}:
            digest = entry["sha256"]
            require(isinstance(digest, str) and re.fullmatch(r"[a-f0-9]{64}", digest), relative)
            rows.append((path, digest))
    require(rows and len(rows) == inventory["original_mp3_count"], "catálogo de originais da baseline")
    return rows


def historical_durations(baseline):
    return {row["mp3_sha256"]: row["duration_seconds"]
            for row in read_json(baseline / "corpus-asr" / "inputs.json")}


def frame_levels(samples, rate, settings):
    size = max(1, round(rate * settings["janela_ms"] / 1000))
    full = len(samples) // size * size
    windows = samples[:full].reshape(-1, size, samples.shape[1])
    levels = np.sqrt(np.mean(windows**2, axis=1, dtype=np.float64))
    return levels, size / rate


def dropouts(levels, seconds, settings):
    limit = 10 ** (settings["dropout_limiar_dbfs"] / 20)
    speech = 10 ** (settings["silencio_dbfs"] / 20)
    quiet = levels <= limit
    edges = np.flatnonzero(np.diff(np.r_[False, quiet, False]))
    for start, end in zip(edges[::2], edges[1::2]):
        duration_ms = (end - start) * seconds * 1000
        if (settings["dropout_minimo_ms"] <= duration_ms <= settings["dropout_maximo_ms"]
                and start > 0 and end < len(levels) and min(levels[start - 1], levels[end]) > speech):
            yield {"inicio_segundos": start * seconds, "fim_segundos": end * seconds}


def acoustic_metrics(samples, rate, settings):
    require(len(samples) > 0 and np.isfinite(samples).all(), "PCM vazio ou inválido")
    levels, frame_seconds = frame_levels(samples, rate, settings)
    silence = 10 ** (settings["silencio_dbfs"] / 20)
    peak = np.max(np.abs(samples), axis=0)
    rms = np.sqrt(np.mean(samples**2, axis=0, dtype=np.float64))
    dc = np.mean(samples, axis=0, dtype=np.float64)
    clipped = np.mean(np.abs(samples) >= settings["clipping_limiar_fs"], axis=0)
    channels = []
    for index, volume in enumerate(levels.T):
        quiet = volume[(volume <= silence) & (volume > 0)]
        active = volume[volume > silence]
        snr = None
        if len(quiet) >= 3 and len(active) >= 3:
            snr = dbfs(float(np.median(active) / np.median(quiet)))
        channels.append({"canal": index + 1, "pico_dbfs": dbfs(float(peak[index])),
                         "rms_dbfs": dbfs(float(rms[index])), "dc_fs": float(dc[index]),
                         "proporcao_no_limiar_clipping": float(clipped[index]),
                         "proporcao_silencio": float(np.mean(volume <= silence)) if len(volume) else None,
                         "snr_estimado_db": snr, "dropouts_suspeitos": list(dropouts(volume, frame_seconds, settings))})
    return channels


def loudness(stderr):
    summary = stderr.rsplit("Summary:", 1)[-1]
    patterns = {"lufs_integrado": r"\bI:\s*(\S+)\s+LUFS",
                "true_peak_dbtp": r"True peak:\s*Peak:\s*(\S+)\s+dBFS",
                "lra_lu": r"\bLRA:\s*(\S+)\s+LU"}
    return {key: number(match.group(1)) if (match := re.search(pattern, summary)) else None
            for key, pattern in patterns.items()}


def decode(path, settings):
    timeout = settings["timeout_segundos"]
    probe = command(["ffprobe", "-v", "error", "-select_streams", "a:0",
                     "-show_entries", "stream=codec_name,sample_rate,channels,bits_per_sample,bits_per_raw_sample,duration:"
                                      "format=duration", "-of", "json", str(path)], timeout)
    metadata = json.loads(probe.stdout)
    streams = metadata.get("streams", [])
    require(len(streams) == 1, "fluxo de áudio")
    stream = streams[0]
    rate, channels = int(stream["sample_rate"]), stream["channels"]
    require(0 < rate <= 192000 and 0 < channels <= 8, "taxa ou canais fora dos limites de leitura")
    declared = number(stream.get("duration")) or number(metadata.get("format", {}).get("duration"))
    limit = min(settings["duracao_maxima_segundos"], MAX_PCM_BYTES // (4 * rate * channels) - 1)
    require(limit > 0 and (declared is None or declared <= limit), "duração excede limite de inspeção")
    decoded = command(["ffmpeg", "-hide_banner", "-nostdin", "-nostats", "-loglevel", "info",
                       "-xerror", "-err_detect", "explode", "-i", str(path), "-map", "0:a:0",
                       "-t", str(limit + 1), "-af", "ebur128=peak=true:framelog=verbose",
                       "-c:a", "pcm_f32le", "-f", "f32le", "pipe:1"], timeout)
    samples = np.frombuffer(decoded.stdout, dtype="<f4").reshape(-1, channels)
    seconds = len(samples) / rate
    require(0 < seconds <= limit, "duração PCM fora dos limites")
    return samples, {
        "codec": stream["codec_name"], "taxa_hz": rate, "canais": channels,
        "bits_por_amostra_pcm": (number(stream.get("bits_per_raw_sample"))
                                 or number(stream.get("bits_per_sample"))) if stream["codec_name"].startswith("pcm_") else None,
        "duracao_declarada_segundos": declared, "duracao_decodificada_segundos": seconds,
        **loudness(decoded.stderr.decode("utf-8", errors="replace")),
    }


def alerts(metrics, channels, profile):
    settings = profile["inspecao"]
    findings = []
    if metrics["canais"] != 1:
        findings.append("canais_diferentes_de_mono")
    if metrics["bits_por_amostra_pcm"] not in (*PCM_DEPTHS, None):
        findings.append("profundidade_pcm_fora_do_perfil")
    if metrics["true_peak_dbtp"] is not None and metrics["true_peak_dbtp"] >= settings["true_peak_alerta_dbtp"]:
        findings.append("true_peak_alto")
    for key, check in {
        "pico_amostra_alto": lambda c: c["pico_dbfs"] is not None and c["pico_dbfs"] >= settings["pico_amostra_alerta_dbfs"],
        "amostras_no_limiar_clipping": lambda c: c["proporcao_no_limiar_clipping"] > 0,
        "dc_offset": lambda c: abs(c["dc_fs"]) >= settings["dc_alerta_fs"],
        "silencio_elevado": lambda c: c["proporcao_silencio"] is not None
                                      and c["proporcao_silencio"] >= settings["silencio_proporcao_alerta"],
        "snr_estimado_baixo": lambda c: c["snr_estimado_db"] is not None and c["snr_estimado_db"] < settings["snr_alerta_db"],
        "dropout_suspeito": lambda c: bool(c["dropouts_suspeitos"]),
    }.items():
        if any(check(channel) for channel in channels):
            findings.append(key)
    return findings


def inspect_file(path, expected_hash, reference_seconds, profile):
    row = {"sha256_esperado": expected_hash, "duracao_referencia_segundos": reference_seconds,
           "sha256": None, "metricas": None, "por_canal": [], "alertas": [], "bloqueios": []}
    try:
        row["sha256"] = sha256(path)
        require(row["sha256"] == expected_hash, "SHA-256 diverge do inventário")
        settings = profile["inspecao"]
        samples, metrics = decode(path, settings)
        metrics["conversao_taxa_tts_necessaria"] = metrics["taxa_hz"] != profile["audio"]["taxa_hz"]
        row["metricas"] = metrics
        channels = acoustic_metrics(samples, metrics["taxa_hz"], settings)
        row["por_canal"] = channels
        if not any(channel["pico_dbfs"] is not None for channel in channels):
            row["bloqueios"].append("pcm_silencioso")
            metrics["lufs_integrado"] = None
        for comparison in (reference_seconds, metrics["duracao_declarada_segundos"]):
            if comparison is not None and abs(metrics["duracao_decodificada_segundos"] - comparison) * 1000 > settings["tolerancia_duracao_ms"]:
                row["bloqueios"].append("duracao_incompativel")
                break
        row["alertas"] = alerts(metrics, channels, profile)
    except FileNotFoundError as error:
        if error.filename in ("ffprobe", "ffmpeg"):
            raise
        row["bloqueios"].append("arquivo_ausente")
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        row["bloqueios"].append("falha_integridade_ou_leitura")
        row["erro"] = str(error)
    row["status"] = "bloqueado" if row["bloqueios"] else "revisao" if row["alertas"] else "aprovado"
    return row


def inspect(baseline, output, profile):
    tools = {}
    for binary in ("ffprobe", "ffmpeg"):
        tools[binary] = command([binary, "-version"], profile["inspecao"]["timeout_segundos"]).stdout.decode().splitlines()[0]
    durations = historical_durations(baseline)
    records = [{"arquivo": path.as_posix(), **inspect_file(baseline / path, expected, durations.get(expected), profile)}
               for path, expected in originals(baseline)]
    summary = {"arquivos": len(records), "com_duracao_de_referencia": sum(
                   row["duracao_referencia_segundos"] is not None for row in records),
               "status": dict(Counter(row["status"] for row in records)),
               "alertas": dict(Counter(flag for row in records for flag in row["alertas"])),
               "bloqueios": dict(Counter(flag for row in records for flag in row["bloqueios"]))}
    report = {"versao_contrato": VERSION, "tipo": "inspecao-acustica-voz", "ferramentas": tools,
              "configuracao": profile["inspecao"], "resumo": summary, "originais": records,
              "metodos": {"loudness": "FFmpeg ebur128, LUFS integrado e true peak.",
                          "snr": "Mediana RMS ativa / mediana RMS de janelas quietas não nulas, por canal.",
                          "dropout": "Janelas quase nulas entre duas janelas ativas, por canal. Indício para escuta.",
                          "reverberacao": "Não estimada. Requer escuta ou referência apropriada.",
                          "clipping": "Razão de amostras acima do limiar no PCM decodificado; MP3 requer interpretação."}}
    (output / "qualidade.json").write_text(json.dumps(report, ensure_ascii=False, indent=2, allow_nan=False) + "\n",
                                          encoding="utf-8")
    with (output / "qualidade.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        fields = ("codec", "taxa_hz", "canais", "bits_por_amostra_pcm", "duracao_decodificada_segundos",
                  "lufs_integrado", "true_peak_dbtp", "lra_lu")
        aggregates = (("pico_dbfs", "pico_maximo_dbfs", max),
                      ("rms_dbfs", "rms_maximo_dbfs", max),
                      ("dc_fs", "dc_maximo_absoluto_fs", lambda values: max(map(abs, values), default=None)),
                      ("proporcao_no_limiar_clipping", "clipping_maximo_proporcao", max),
                      ("proporcao_silencio", "silencio_maximo_proporcao", max),
                      ("snr_estimado_db", "snr_estimado_minimo_db", min))
        writer.writerow(("arquivo", "status", *fields, *(label for _, label, _ in aggregates),
                         "dropouts_suspeitos", "alertas", "bloqueios", "sha256"))
        for row in records:
            channels = row["por_canal"]
            aggregate_values = []
            for key, _, aggregate in aggregates:
                values = [channel[key] for channel in channels if channel[key] is not None]
                aggregate_values.append(aggregate(values) if values else None)
            writer.writerow((row["arquivo"], row["status"], *((row["metricas"] or {}).get(key) for key in fields),
                             *aggregate_values, sum(len(c["dropouts_suspeitos"]) for c in channels),
                             ", ".join(row["alertas"]), ", ".join(row["bloqueios"]), row["sha256"]))
    return summary
