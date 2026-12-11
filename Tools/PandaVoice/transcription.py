"""Dois passes locais independentes e relatório de consenso."""

from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import csv
import json
import math
from pathlib import Path

from contracts import VERSION, read_json, require, sha256
from consensus import compare, consensus, normalize


def read_segmentation(folder):
    path = folder / "segmentacao.json"
    run = read_json(folder / "execucao.json")
    require(type(run.get("versao_contrato")) is int and run["versao_contrato"] == VERSION
            and run.get("tipo") == "execucao-voz" and run.get("etapa") == "segmentar"
            and run.get("status") == "concluida" and run.get("artefatos", {}).get(path.name) == sha256(path),
            "execução de segmentação íntegra")
    manifest = read_json(path)
    require(manifest.get("tipo") == "segmentacao-voz" and manifest.get("versao_contrato") == VERSION,
            "contrato de segmentação")
    return manifest, run["artefatos"]


def verified_audio(folder, piece, hashes):
    relative = Path(piece["arquivo"])
    require(len(relative.parts) == 2 and relative.parts[0] == "wavs" and relative.suffix == ".wav"
            and relative.name not in (".", ".."), "caminho de trecho")
    audio = folder / relative
    require(hashes.get(relative.as_posix()) == piece["sha256"] == sha256(audio), relative.as_posix())
    return audio


def confidence(value):
    return value if value is not None and math.isfinite(value) else None


def transcribe(model, audio, profile):
    options = profile["asr"]
    vad = profile["transcricao"]["vad_ativado"]
    segments, info = model.transcribe(
        str(audio), language=options["idioma"], beam_size=options["beam_size"],
        temperature=options["temperatura"], condition_on_previous_text=options["condicionar_texto_anterior"],
        vad_filter=vad, vad_parameters={"threshold": options["vad_limiar"],
                                        "min_silence_duration_ms": options["vad_silencio_ms"],
                                        "speech_pad_ms": options["vad_padding_ms"]} if vad else None)
    raw = [{"start": item.start, "end": item.end, "text": item.text,
            "avg_logprob": confidence(item.avg_logprob), "no_speech_prob": confidence(item.no_speech_prob)}
           for item in segments]
    return {"text": "".join(s["text"] for s in raw), "segments": raw,
            "duracao_segundos": info.duration, "duracao_pos_vad_segundos": info.duration_after_vad}


def resume_records(previous, output, profile):
    if previous is None:
        return {}
    past = read_json(previous / "execucao.json")
    current = read_json(output / "execucao.json")
    require(past.get("etapa") == "transcrever" and past.get("status") in ("iniciada", "falhou")
            and past.get("configuracao_efetiva") == profile
            and all(past.get("entradas", {}).get(name) == identity
                    for name, identity in current["entradas"].items() if name != "retomada"), "origem da retomada compatível")
    journal = previous / "asr-bruto.jsonl"
    require(sha256(journal) == current["entradas"]["retomada"]["asr-bruto.jsonl"]["sha256"], "hash do ASR bruto anterior")
    records = {}
    for line in journal.read_text(encoding="utf-8").splitlines():
        row = json.loads(line)
        key = row["trecho"], row["passe"]
        require(key not in records and key[1] in ("a", "b")
                and row["text"] == "".join(item["text"] for item in row["segments"]), "ASR bruto anterior")
        records[key] = row
    return records


def run(baseline, segmented, models, output, profile, previous=None):
    from faster_whisper import WhisperModel

    manifest, hashes = read_segmentation(segmented)
    scripts = {row["mp3_sha256"]: row["script_reference"]
               for row in read_json(baseline / "corpus-asr/inputs.json")}
    require(sha256(models[0] / "model.bin") != sha256(models[1] / "model.bin"),
            "dois checkpoints ASR distintos")
    asr = profile["asr"]
    pass_names = ("a", "b")
    engines = [WhisperModel(str(path), device=asr["dispositivo"], compute_type=asr["precisao"],
                            cpu_threads=asr["threads"], local_files_only=True) for path in models]
    records = []
    sources = []
    seen = set()
    resumed = resume_records(previous, output, profile)
    reused_count = len(resumed)
    raw_path = output / "asr-bruto.jsonl"
    with raw_path.open("x", encoding="utf-8", newline="\n") as journal, ThreadPoolExecutor(2) as pool:
        for index, source in enumerate(manifest["originais"], 1):
            script = scripts.get(source["sha256_origem"])
            pieces = []
            for piece in source["trechos"]:
                audio = verified_audio(segmented, piece, hashes)
                identifier = piece["arquivo"]
                require(identifier not in seen, "trecho duplicado")
                seen.add(identifier)
                queued = {label: pool.submit(transcribe, engine, audio, profile)
                          for label, engine in zip(pass_names, engines, strict=True)
                          if (identifier, label) not in resumed}
                passes = {}
                for label in pass_names:
                    result = queued[label].result() if label in queued else resumed.pop((identifier, label))
                    journal.write(json.dumps({"trecho": identifier, "passe": label, **result},
                                             ensure_ascii=False, allow_nan=False) + "\n")
                    journal.flush()
                    passes[label] = result
                pieces.append((piece, passes))
            full = {label: " ".join(passes[label]["text"] for _, passes in pieces) for label in pass_names}
            script_metrics = {label: compare(script, full[label]) for label in pass_names} if script else None
            matched = all(normalize(script) == normalize(full[label]) for label in pass_names) if script else None
            sources.append({"origem": source["arquivo"], "sha256": source["sha256_origem"],
                            "source_script": script, "comparacao_roteiro": script_metrics,
                            "consenso_lexical_com_roteiro": matched, "status_segmentacao": source["status"]})
            for piece, passes in pieces:
                result = consensus(passes["a"], passes["b"], matched, profile["transcricao"]["lacuna_sem_fala_alerta"])
                records.append({"trecho": piece["arquivo"], "origem": source["arquivo"], "source_script": script,
                                "intervalo_amostras": [piece["inicio_amostra"], piece["fim_amostra"]],
                                "asr_raw": {label: {"arquivo": raw_path.name, "trecho": piece["arquivo"], "passe": label}
                                            for label in pass_names},
                                "alignment": {"status": "pendente", "confidence": None}, **result})
            print(f"{index}/{len(manifest['originais'])} origens, {len(records)} trechos", flush=True)

    require(not resumed, "trechos do ASR bruto anterior fora do manifesto")
    summary = {"originais": len(sources), "trechos": len(records), "passes": len(records) * len(pass_names),
               "passes_reaproveitados": reused_count,
               "status": dict(Counter(row["status"] for row in records)),
               "categorias_entre_passes": dict(Counter(item["categoria"] for row in records for item in row["divergencias"])),
               "motivos_revisao": dict(Counter(reason for row in records for reason in row["motivos_revisao"])),
               "originais_com_roteiro": sum(row["source_script"] is not None for row in sources)}
    report = {"versao_contrato": VERSION, "tipo": "consenso-transcricao-voz", "resumo": summary,
              "modelos": {label: {"snapshot": str(path), "sha256": sha256(path / "model.bin")}
                          for label, path in zip(pass_names, models, strict=True)},
              "metodo": "WER/CER/MER entre A (referência) e B. Roteiro comparado à gravação integral, sem assumir que é literal.",
              "originais": sources, "trechos": records}
    (output / "transcricao.json").write_text(json.dumps(report, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                           encoding="utf-8")
    with (output / "revisao.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "origem", "status", "A normalizado", "B normalizado", "WER", "CER", "MER",
                         "categorias", "motivos", "texto para treino"))
        for row in records:
            texts, metrics = row["normalized_text"], row["metricas"]
            writer.writerow((row["trecho"], row["origem"], row["status"], texts["referencia"], texts["hipotese"],
                             metrics["wer"], metrics["cer"], metrics["mer"], ", ".join(row["categorias"]),
                             ", ".join(row["motivos_revisao"]), row["training_text"]))
    return summary
