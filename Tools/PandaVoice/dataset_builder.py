"""Publicação local de datasets aprovados, com separação por gravação."""

from collections import Counter
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
import wave

from contracts import VERSION, read_json, require, sha256
from curation import load_gate, write_json
from quality_gate import STATES, audio_error, unique_index


DATASET_VERSION = 2
SPLITS = ("train", "validation", "test")
WAV_NAME = re.compile(r"original_[0-9]+_[0-9]+\.wav")
HASH = re.compile(r"[0-9a-f]{64}")


def stable_hash(value):
    return hashlib.sha256(json.dumps(value, ensure_ascii=False, sort_keys=True,
                                     separators=(",", ":"), allow_nan=False).encode()).hexdigest()


def grouped_split(origins, config):
    """Aloca pelo número de gravações e reserva pelo menos uma por partição."""
    groups = sorted(set(origins), key=lambda source: (stable_hash([config["seed"], source]), source))
    require(len(groups) >= len(SPLITS), "três gravações distintas para dividir o dataset")
    quota = {split: 1 for split in SPLITS}
    targets = {split: len(groups) * config["proporcoes"][split] for split in SPLITS}
    for _ in range(len(groups) - len(SPLITS)):
        winner = max(SPLITS, key=lambda split: targets[split] - 100 * quota[split])
        quota[winner] += 1
    result = {}
    cursor = 0
    for split in SPLITS:
        for origin in groups[cursor:cursor + quota[split]]:
            result[origin] = split
        cursor += quota[split]
    return result


def writable_text(text):
    return isinstance(text, str) and bool(text.strip()) and not any(char in text for char in "|\r\n\0")


def split_summary(records):
    result = {}
    for split in SPLITS:
        selected = [row for row in records if row["split"] == split]
        result[split] = {"trechos": len(selected), "gravacoes": len({row["source"] for row in selected}),
                         "duracao_segundos": sum(row["duracao_segundos"] for row in selected)}
    return result


def dataset_id(manifest):
    return "panda-" + stable_hash({key: value for key, value in manifest.items() if key != "versao_dataset"})


def validate_dataset(directory, manifest):
    require(manifest.get("status") == "pronto",
            f"dataset indisponível para treino ({manifest.get('status', 'sem status')})")
    require(manifest.get("versao_dataset") == dataset_id(manifest), "versão do manifesto")
    rows = manifest.get("records")
    require(isinstance(rows, list) and rows, "registros do dataset")
    names, recordings, audio_hashes = set(), {}, {}
    for row in rows:
        name, split, source = (row[key] for key in ("file", "split", "source"))
        require(isinstance(name, str) and WAV_NAME.fullmatch(name) and name not in names and split in SPLITS
                and isinstance(source, str) and HASH.fullmatch(source) and writable_text(row["text"])
                and row.get("status_curadoria") == "aprovado", "registro de dataset aprovado")
        require(recordings.setdefault(source, split) == split, "uma gravação em mais de uma partição")
        path = directory / "wavs" / name
        require(path.resolve().is_relative_to(directory.resolve()) and sha256(path) == row["sha256"], name)
        require(audio_hashes.setdefault(row["sha256"], split) == split, "áudio idêntico em partições diferentes")
        names.add(name)
    require(set(recordings.values()) == set(SPLITS) and manifest["particoes"] == split_summary(rows),
            "cobertura das partições")
    return manifest


def read_curation(directory, gate_folder, gate_digest):
    path = directory / "curadoria.json"
    record = read_json(directory / "execucao.json")
    require(record.get("versao_contrato") == VERSION and record.get("tipo") == "execucao-voz"
            and record.get("etapa") == "reavaliar-curadoria" and record.get("status") == "concluida"
            and record.get("artefatos", {}).get(path.name) == sha256(path), "execução de curadoria íntegra")
    entries = record["entradas"]
    require(entries.get("quality-gate.json", {}).get("sha256") == gate_digest
            and entries.get("execucao.json", {}).get("sha256") == sha256(gate_folder / "execucao.json"),
            "curadoria pertence ao Quality Gate")
    data = read_json(path)
    require(data.get("versao_contrato") == VERSION and data.get("tipo") == "curadoria-voz"
            and data.get("quality_gate_sha256") == gate_digest, "contrato de curadoria")
    return data


def select_clips(gate, curated, segmentation):
    previous = unique_index(gate["trechos"], "trecho", "decisões do Gate")
    reviewed = unique_index(curated["trechos"], "trecho", "decisões da curadoria")
    require(previous.keys() == reviewed.keys() and curated["configuracao"] == gate["configuracao"],
            "curadoria cobre o Gate e sua política")
    pieces = [(source, piece) for source in segmentation["originais"] for piece in source["trechos"]]
    require(len(pieces) == len(previous) and {piece["arquivo"] for _, piece in pieces} == previous.keys(),
            "segmentação cobre a curadoria")
    approved, counts = [], Counter()
    for source, piece in pieces:
        name = piece["arquivo"]
        old, decision = previous[name], reviewed[name]
        require(old["origem"] == decision["origem"] == source["arquivo"]
                and old["sha256_wav"] == decision["sha256_wav"] == piece["sha256"]
                and old["status"] == decision["status_anterior"] and decision["status"] in STATES,
                f"identidade e decisão de {name}")
        counts[decision["status"]] += 1
        if decision["status"] != "aprovado":
            continue
        digest = source["sha256_origem"]
        require(isinstance(digest, str) and HASH.fullmatch(digest) and writable_text(decision["texto_treino"]),
                f"origem e texto aprovados de {name}")
        if old["status"] != "aprovado":
            review = decision.get("curadoria") or {}
            require(old["status"] == "revisao" and review.get("escuta_confirmada") is True
                    and review.get("acao") in ("confirmar", "corrigir") and review.get("trecho") == name
                    and review.get("sha256_wav") == piece["sha256"]
                    and writable_text(review.get("texto")) and review["texto"].strip() == decision["texto_treino"],
                    f"aprovação após escuta de {name}")
        approved.append((source, piece, decision))
    return approved, {state: counts[state] for state in STATES}


def render_pcm(source, destination, rate, timeout):
    subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-n", "-i", str(source), "-map", "0:a:0",
                    "-map_metadata", "-1", "-ac", "1", "-ar", str(rate), "-c:a", "pcm_s16le", str(destination)],
                   check=True, capture_output=True, timeout=timeout)
    with wave.open(str(destination), "rb") as clip:
        require((clip.getframerate(), clip.getnchannels(), clip.getsampwidth()) == (rate, 1, 2)
                and clip.getnframes() > 0, destination.name)
        return clip.getnframes() / rate


def run(gate_folder, curation_folder, output, profile):
    gate, dirs, gate_digest = load_gate(gate_folder)
    curated = read_curation(curation_folder, gate_folder, gate_digest)
    segments = dirs["segmentacao"]
    segment_report = read_json(segments / "segmentacao.json")
    hashes = read_json(segments / "execucao.json")["artefatos"]
    approved, counts = select_clips(gate, curated, segment_report)
    groups = {source["sha256_origem"] for source, _, _ in approved}
    status = "sem_aprovados" if not approved else "origens_insuficientes" if len(groups) < len(SPLITS) else "pronto"
    settings = profile["dataset"]
    rate = profile["audio"]["taxa_hz"]
    records = []
    with TemporaryDirectory(prefix=".dataset-", dir=output) as scratch:
        staging = Path(scratch) / "dataset"
        staging.mkdir()
        for _, piece, _ in approved:
            name = piece["arquivo"]
            require(not audio_error(segments, name, piece["sha256"], hashes.get(name)), f"WAV aprovado íntegro: {name}")
        if status == "pronto":
            assignment = grouped_split(groups, settings)
            wavs = staging / "wavs"
            wavs.mkdir()
            for source, piece, decision in sorted(approved, key=lambda row: row[1]["arquivo"]):
                original = piece["arquivo"]
                name = Path(original).name
                require(WAV_NAME.fullmatch(name), name)
                target = wavs / name
                duration = render_pcm(segments / original, target, rate, profile["inspecao"]["timeout_segundos"])
                source_seconds = (piece["fim_amostra"] - piece["inicio_amostra"]) / source["taxa_hz"]
                require(math.isclose(duration, source_seconds, abs_tol=1 / rate), f"duração preservada de {name}")
                origin = source["sha256_origem"]
                records.append({"file": name, "split": assignment[origin], "source": origin,
                                "origem": source["arquivo"], "trecho": original, "status_curadoria": "aprovado",
                                "text": decision["texto_treino"], "sha256_entrada": piece["sha256"],
                                "sha256": sha256(target), "duracao_segundos": duration})
            for split in SPLITS:
                with (staging / f"{split}.csv").open("w", encoding="utf-8", newline="") as stream:
                    csv.writer(stream, delimiter="|", lineterminator="\n").writerows(
                        (row["file"], row["text"]) for row in records if row["split"] == split)
        manifest = {"tipo": "dataset-voz", "versao_contrato": DATASET_VERSION, "status": status,
                    "audio": "WAV PCM16 mono", "sample_rate": rate, "politica_particao": settings,
                    "evidencias": {"quality_gate_sha256": gate_digest,
                                   "curadoria_sha256": sha256(curation_folder / "curadoria.json"),
                                   "segmentacao_sha256": sha256(segments / "segmentacao.json")},
                    "decisoes_curadoria": counts, "gravacoes_aprovadas": len(groups), "particoes": split_summary(records),
                    "records": records}
        manifest["versao_dataset"] = dataset_id(manifest)
        if status == "pronto":
            validate_dataset(staging, manifest)
        write_json(staging / "manifest.json", manifest)
        staging.rename(output / "dataset")
    return {"versao_dataset": manifest["versao_dataset"], "status_dataset": status,
            "decisoes_curadoria": counts, "gravacoes_aprovadas": len(groups), "particoes": manifest["particoes"]}
