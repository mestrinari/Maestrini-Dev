"""Treino versionado e comparação local em teste reservado."""

from collections import Counter, defaultdict
from importlib.metadata import version
import json
import os
from pathlib import Path
import shutil
import statistics
import subprocess
import sys
import tempfile
import time
import wave

from consensus import edit_counts, normalize
from contracts import VERSION, read_dataset, read_json, require, sha256
from curation import write_json
from dataset_builder import DATASET_VERSION, dataset_id, stable_hash


BASELINES = {"v1": "pt_BR-panda-experimental.onnx", "v2": "pt_BR-panda-v2.onnx"}
REQUIRED_BASELINE = ("reproducao/app_worker.py", "datasets/v1/manifest.json", "datasets/v2/manifest.json")


def dataset_manifest(folder):
    manifest = read_json(folder / "manifest.json")
    require(manifest.get("tipo") == "dataset-voz" and manifest.get("versao_contrato") == DATASET_VERSION
            and manifest.get("versao_dataset") == dataset_id(manifest), "manifesto versionado da Etapa 11")
    status = manifest.get("status")
    require(status in ("pronto", "sem_aprovados", "origens_insuficientes"), "estado do dataset")
    if status == "pronto":
        return read_dataset(folder)
    require(manifest.get("records") == [] and all(part["trechos"] == 0 for part in manifest["particoes"].values()),
            "partições devem permanecer vazias quando o dataset está indisponível")
    return manifest


def baseline_snapshot(root):
    verified = {}
    for line in (root / "SHA256SUMS").read_text(encoding="utf-8").splitlines():
        digest, relative = line.split("  ", 1)
        require(relative not in verified, "índice da baseline sem duplicatas")
        verified[relative] = digest
    files = [*REQUIRED_BASELINE]
    for filename in BASELINES.values():
        files.extend((f"modelos/{filename}", f"modelos/{filename}.json"))
    return {filename: checked_baseline_file(root, filename, verified) for filename in files}


def checked_baseline_file(root, name, verified):
    path = root / name
    digest = sha256(path)
    require(digest == verified.get(name), f"baseline íntegra: {name}")
    return {"sha256": digest, "caminho": str(path.absolute())}


def historical_exposure(root):
    v1 = read_json(root / "datasets/v1/manifest.json")["records"]
    v2 = read_json(root / "datasets/v2/manifest.json")["records"]
    origins = {row["number"]: row["source_mp3_sha256"] for row in v1}
    return {
        "v1_corpus": set(origins.values()),
        "v2_treino": {origins[row["source"]] for row in v2 if row["split"] == "train"},
        "v2_validacao": {origins[row["source"]] for row in v2 if row["split"] == "validation"},
    }


def render_audio(python, worker, model, output, text, settings):
    # Sempre o mesmo worker congelado, com a semente aplicada no processo do ONNX Runtime.
    wrapper = ("import onnxruntime,runpy,sys; onnxruntime.set_seed(int(sys.argv.pop(1))); "
               "sys.argv=sys.argv[1:]; runpy.run_path(sys.argv[0],run_name='__main__')")
    start = time.perf_counter()
    with output.open("xb") as stream:
        subprocess.run([str(python), "-c", wrapper, str(settings["seed_sintese"]), str(worker), str(model),
                        "67108864", "73", "74"], input=text.encode("utf-8"), stdout=stream, stderr=subprocess.PIPE,
                       timeout=settings["timeout_sintese_segundos"], check=True)
    elapsed = time.perf_counter() - start
    with wave.open(str(output), "rb") as audio:
        require(audio.getnchannels() == 1 and audio.getsampwidth() == 2 and audio.getnframes() > 0, output.name)
        duration = audio.getnframes() / audio.getframerate()
    return {"duracao_audio_segundos": duration, "tempo_total_segundos": elapsed, "rtf": elapsed / duration}


def recognize_batch(python, model, profile, paths, output):
    request = output / "pedido-asr.json"
    result = output / "resposta-asr.json"
    write_json(request, {"modelo": str(model), "perfil": profile, "arquivos": {key: str(path) for key, path in paths.items()}})
    subprocess.run([str(python), "-B", str(Path(__file__).resolve()), str(request), str(result)], check=True,
                   timeout=profile["benchmark"]["timeout_asr_segundos"],
                   env={**os.environ, "HF_HUB_OFFLINE": "1", "TRANSFORMERS_OFFLINE": "1"})
    data = read_json(result)
    require(data["transcricoes"].keys() == paths.keys(), "ASR cobriu todas as sínteses")
    return data


def asr_process(request, destination):
    from faster_whisper import WhisperModel
    from transcription import transcribe

    job = read_json(request)
    profile = job["perfil"]
    cfg = profile["asr"]
    model = WhisperModel(job["modelo"], device=cfg["dispositivo"], compute_type=cfg["precisao"],
                         cpu_threads=cfg["threads"], local_files_only=True)
    results = {key: transcribe(model, Path(path), profile)["text"] for key, path in job["arquivos"].items()}
    write_json(destination, {"transcricoes": results, "faster_whisper": version("faster-whisper")})


def evaluate(test, voices, paths, observations, texts, exposure):
    records = []
    total = defaultdict(Counter)
    times = defaultdict(list)
    for clip in test:
        reference = normalize(clip["text"])
        require(bool(reference), f"referência de teste no trecho {clip['file']}")
        source = clip["source"]
        comparison = {}
        for name in voices:
            key = f"{name}/{clip['file']}"
            transcript = texts[key]
            hypothesis = normalize(transcript)
            words, chars = reference.split(), len(reference)
            edits = sum(edit_counts(words, hypothesis.split()))
            char_edits = sum(edit_counts(reference, hypothesis))
            counter = total[name]
            counter.update(palavras=len(words), caracteres=chars, erros_palavras=edits, erros_caracteres=char_edits)
            times[name].append(observations[key]["rtf"])
            comparison[name] = {"asr": transcript, "wer": edits / len(words), "cer": char_edits / chars,
                                "arquivo": paths[key], **observations[key]}
        records.append({"trecho": clip["file"], "origem": source, "referencia": clip["text"],
                        "exposicao_historica": {"v1_corpus": source in exposure["v1_corpus"],
                                               "v2_treino": source in exposure["v2_treino"],
                                               "v2_validacao": source in exposure["v2_validacao"]},
                        "vozes": comparison})
    aggregate = {name: {**counts, "wer": counts["erros_palavras"] / counts["palavras"],
                        "cer": counts["erros_caracteres"] / counts["caracteres"],
                        "rtf_mediano": statistics.median(times[name])} for name, counts in total.items()}
    return records, aggregate


def run(args, output, profile, evidence):
    manifest = dataset_manifest(args.dataset)
    dataset_version = manifest["versao_dataset"]
    state = manifest["status"]
    if state != "pronto":
        report = {"tipo": "benchmark-voz", "versao_contrato": VERSION, "dataset": dataset_version,
                  "status": "bloqueado", "motivo": state, "treino_executado": False, "trechos_testados": 0,
                  "particoes": manifest["particoes"]}
        write_json(output / "benchmark.json", report)
        return report

    from training import export, train

    voice_dir = output / "modelo"
    train_dir = output / "treino"
    result = train(args.dataset, args.checkpoint_base, train_dir, profile)
    voice_dir.mkdir()
    candidate = voice_dir / "panda-candidato.onnx"
    export(train_dir / "best.ckpt", candidate, profile)
    candidate_config = candidate.with_suffix(".onnx.json")
    shutil.copyfile(train_dir / "voice.onnx.json", candidate_config)
    recipe = {"dataset": dataset_version, "base_sha256": evidence["checkpoint_base"]["sha256"],
              "taxa_hz": profile["audio"]["taxa_hz"], "treino": profile["treino"], "exportacao": profile["exportacao"],
              "implementacao": evidence["implementacao"], "ambiente": evidence["ambiente"]}
    model = {"receita": recipe, "versao_receita": stable_hash(recipe), "checkpoint_sha256": sha256(train_dir / "best.ckpt"),
             "onnx_sha256": sha256(candidate), "config_sha256": sha256(candidate_config),
             "treino": result, "selecao": "menor val_mel na partição validation"}
    model["versao_modelo"] = "panda-voz-" + stable_hash(model)
    write_json(voice_dir / "manifesto-modelo.json", model)

    test = [row for row in manifest["records"] if row["split"] == "test"]
    voices = {name: args.baseline / "modelos" / filename for name, filename in BASELINES.items()}
    voices["candidato"] = candidate
    paths, observations = {}, {}
    for name, filename in voices.items():
        (output / "amostras" / name).mkdir(parents=True)
        for clip in test:
            key = f"{name}/{clip['file']}"
            path = output / "amostras" / key
            paths[key] = path
            observations[key] = render_audio(args.python_piper, args.baseline / REQUIRED_BASELINE[0], filename,
                                              path, clip["text"], profile["benchmark"])
    with tempfile.TemporaryDirectory(prefix=".asr-", dir=output) as directory:
        measured = recognize_batch(args.python_asr, args.modelo_asr, profile, paths, Path(directory))
    recordings, aggregate = evaluate(test, voices, {key: str(path.relative_to(output).as_posix())
                                     for key, path in paths.items()}, observations, measured["transcricoes"],
                                     historical_exposure(args.baseline))
    report = {"tipo": "benchmark-voz", "versao_contrato": VERSION, "status": "concluido",
              "dataset": dataset_version, "versao_modelo": model["versao_modelo"],
              "treino_executado": True, "trechos_testados": len(test), "faster_whisper": measured["faster_whisper"],
              "metodo": "WER/CER pelo ASR e RTF incluindo inicialização do worker Piper. Timbre requer escuta.",
              "exposicao_v1": "Participação no corpus histórico, com identidade de treino por gravação indisponível.",
              "metricas": aggregate, "trechos": recordings, "particoes": manifest["particoes"]}
    write_json(output / "benchmark.json", report)
    return {key: value for key, value in report.items() if key != "trechos"}


if __name__ == "__main__":
    asr_process(Path(sys.argv[1]), Path(sys.argv[2]))
