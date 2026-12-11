"""Transcribe or benchmark a WAV using Panda's offline faster-whisper profile."""

import argparse
import contextlib
from dataclasses import asdict
from datetime import datetime, timezone
import hashlib
import json
import math
import os
from pathlib import Path
import re
import stat
import sys
import tempfile
import time
import uuid


MAX_PROFILE = 32 * 1024
MAX_AUDIO = 256 * 1024 * 1024
MAX_TEXT = 1024 * 1024
DEFAULT_CACHE = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace"
MODELS = ("small", "medium")
EXIT_CODES = {"invalidProfile": 2, "missingModel": 74, "missingRuntime": 75,
              "missingTokenizer": 76, "transcriptLimit": 77, "invalidAudio": 78,
              "inferenceFailed": 1}


class AsrError(Exception):
    def __init__(self, code, detail=None):
        self.code = code
        super().__init__(detail or code)


def read_limited(path, maximum):
    with path.open("rb") as input_file:
        data = input_file.read(maximum + 1)
    if len(data) > maximum:
        raise ValueError(f"Arquivo acima do limite de {maximum} bytes.")
    return data


def unique_keys(items):
    result = {}
    for name, value in items:
        if name in result:
            raise ValueError(f"Campo repetido no perfil ASR: {name}.")
        result[name] = value
    return result


def parse_profile(data):
    if len(data) > MAX_PROFILE:
        raise ValueError("O perfil ASR excede 32 KiB.")
    profile = json.loads(data, object_pairs_hook=unique_keys)

    def fields(value, field, validators):
        if not isinstance(value, dict) or value.keys() != validators.keys():
            raise ValueError(f"Campos inesperados ou ausentes no perfil ASR: {field}.")
        for key, check in validators.items():
            if not check(value[key]):
                raise ValueError(f"Valor inválido no perfil ASR: {field}.{key}.")

    def number(lower, upper, integer=False, nullable=False, exclusive_lower=False):
        def valid(value):
            if value is None:
                return nullable
            return (type(value) in ((int,) if integer else (int, float))
                    and (lower < value if exclusive_lower else lower <= value) and value <= upper)
        return valid

    def prompt(value):
        return value is None or isinstance(value, str) and len(value.encode("utf-16-le")) <= 2048 and "\x00" not in value

    fields(profile, "perfil", {
        "schemaVersion": number(1, 1, integer=True),
        "name": lambda v: isinstance(v, str) and re.fullmatch(r"[A-Za-z0-9_.-]{1,64}", v),
        "language": lambda v: isinstance(v, str) and re.fullmatch(r"[a-z]{2,3}", v),
        "fasterWhisper": lambda v: isinstance(v, dict),
        "whisperNet": lambda v: isinstance(v, dict),
    })
    fields(profile["fasterWhisper"], "fasterWhisper", {
        "device": lambda v: v == "cpu",
        "computeType": lambda v: v in ("auto", "default", "float32", "int8", "int8_float32", "int16"),
        "cpuThreads": number(1, 256, integer=True),
        "numWorkers": number(1, 16, integer=True),
        "beamSize": number(1, 32, integer=True),
        "bestOf": number(1, 32, integer=True),
        "patience": number(0, 10, exclusive_lower=True),
        "temperatures": lambda v: isinstance(v, list) and 1 <= len(v) <= 12 and all(number(0, 1)(n) for n in v),
        "conditionOnPreviousText": lambda v: type(v) is bool,
        "compressionRatioThreshold": number(0, 100, nullable=True, exclusive_lower=True),
        "logProbThreshold": number(-100, 0, nullable=True),
        "noSpeechThreshold": number(0, 1, nullable=True),
        "initialPrompt": prompt,
        "wordTimestamps": lambda v: type(v) is bool,
        "randomSeed": number(0, 2147483647, integer=True, nullable=True),
        "vadEnabled": lambda v: type(v) is bool,
        "vadThreshold": number(0, 1, nullable=True),
        "minSpeechDurationMs": number(0, 60000, integer=True, nullable=True),
        "minSilenceDurationMs": number(0, 60000, integer=True, nullable=True),
        "speechPadMs": number(0, 60000, integer=True, nullable=True),
    })
    fields(profile["whisperNet"], "whisperNet", {
        "cpuThreads": number(1, 256, integer=True, nullable=True), "initialPrompt": prompt,
    })
    return profile


def transcribe(input_audio, model_name, cache, profile, observation):
    os.environ["HF_HUB_OFFLINE"] = "1"
    try:
        import ctranslate2
        import faster_whisper
        from faster_whisper import download_model, WhisperModel
        from huggingface_hub.utils import LocalEntryNotFoundError
    except ImportError as error:
        raise AsrError("missingRuntime") from error

    observation["runtime"] = {"python": sys.version.split()[0], "fasterWhisper": faster_whisper.__version__,
                              "ctranslate2": ctranslate2.__version__}
    try:
        model_path = Path(download_model(model_name, cache_dir=cache, local_files_only=True))
    except LocalEntryNotFoundError as error:
        raise AsrError("missingModel") from error
    try:
        tokenizer = (model_path / "tokenizer.json").stat()
    except OSError as error:
        raise AsrError("missingTokenizer") from error
    if not stat.S_ISREG(tokenizer.st_mode) or tokenizer.st_size == 0:
        raise AsrError("missingTokenizer")
    try:
        with (model_path / "model.bin").open("rb") as weights:
            version = os.fstat(weights.fileno())
            if version.st_size == 0:
                raise AsrError("missingModel")
            weights_hash = hashlib.file_digest(weights, "sha256").hexdigest()
    except OSError as error:
        raise AsrError("missingModel") from error
    if model_path.parent.name == "snapshots":
        observation["modelRevision"] = model_path.name

    config = profile["fasterWhisper"]
    seed = config["randomSeed"]
    if seed is not None:
        ctranslate2.set_random_seed(seed)
    model = WhisperModel(str(model_path), device=config["device"], compute_type=config["computeType"],
                         cpu_threads=config["cpuThreads"], num_workers=config["numWorkers"], local_files_only=True)
    loaded = (model_path / "model.bin").stat()
    if (version.st_dev, version.st_ino, version.st_size, version.st_mtime_ns) != (
            loaded.st_dev, loaded.st_ino, loaded.st_size, loaded.st_mtime_ns):
        raise AsrError("inferenceFailed", "O arquivo dos pesos mudou durante a carga do modelo.")
    observation["modelSha256"] = weights_hash
    effective = {
        "device": getattr(model.model, "device", None),
        "computeType": getattr(model.model, "compute_type", None),
        "cpuThreads": getattr(model.model, "num_threads_per_replica", None),
        "numWorkers": getattr(model.model, "num_replicas", None),
        "randomSeed": seed, "language": None, "decodingOptions": None, "vadEnabled": None, "vadOptions": None,
    }
    observation["effectiveConfiguration"] = effective

    vad = {key: config[value] for key, value in (
        ("threshold", "vadThreshold"), ("min_speech_duration_ms", "minSpeechDurationMs"),
        ("min_silence_duration_ms", "minSilenceDurationMs"), ("speech_pad_ms", "speechPadMs"),
    ) if config[value] is not None}
    with tempfile.TemporaryFile() as audio:
        digest = hashlib.sha256()
        count = 0
        while chunk := input_audio.read(64 * 1024):
            count += len(chunk)
            if count > MAX_AUDIO:
                raise AsrError("invalidAudio", "O WAV excede o limite de 256 MiB.")
            digest.update(chunk)
            audio.write(chunk)
        if count == 0:
            raise AsrError("invalidAudio", "O WAV está vazio.")
        observation["audioSha256"] = digest.hexdigest()
        audio.seek(0)
        segments, info = model.transcribe(
            audio, language=profile["language"], beam_size=config["beamSize"], best_of=config["bestOf"],
            patience=config["patience"], temperature=config["temperatures"],
            condition_on_previous_text=config["conditionOnPreviousText"],
            compression_ratio_threshold=config["compressionRatioThreshold"], log_prob_threshold=config["logProbThreshold"],
            no_speech_threshold=config["noSpeechThreshold"], initial_prompt=config["initialPrompt"],
            word_timestamps=config["wordTimestamps"], vad_filter=config["vadEnabled"], vad_parameters=vad or None,
        )
        effective["language"] = info.language
        effective["decodingOptions"] = asdict(info.transcription_options)
        effective["vadEnabled"] = info.vad_options is not None
        if info.vad_options is not None:
            vad_options = asdict(info.vad_options)
            if not math.isfinite(vad_options["max_speech_duration_s"]):
                vad_options["max_speech_duration_s"] = None
            effective["vadOptions"] = vad_options
        observation["audioSeconds"] = info.duration
        if info.duration > 15 * 60:
            raise AsrError("invalidAudio", "O WAV excede o limite de 15 minutos.")
        parts = []
        remaining = MAX_TEXT
        for segment in segments:
            text = segment.text.strip()
            if not text:
                continue
            remaining -= len(text.encode("utf-8")) + bool(parts)
            if remaining < 0:
                raise AsrError("transcriptLimit")
            parts.append(text)
        return " ".join(parts)


def word_error_rate(reference, transcript):
    expected = re.findall(r"\w+", reference.casefold())
    actual = re.findall(r"\w+", transcript.casefold())
    if not expected:
        raise ValueError("A referência precisa conter pelo menos uma palavra.")
    if len(expected) * len(actual) > 100_000_000:
        raise ValueError("A referência e a transcrição são longas demais para calcular WER em uma única execução.")
    previous = list(range(len(actual) + 1))
    for i, word in enumerate(expected, 1):
        current = [i]
        for j, other in enumerate(actual, 1):
            current.append(min(current[-1] + 1, previous[j] + 1, previous[j - 1] + (word != other)))
        previous = current
    return previous[-1] / len(expected)


def save_run(directory, record):
    directory.mkdir(parents=True, exist_ok=True)
    name = record["executionId"].replace("-", "")
    temporary = directory / f".{name}.tmp"
    try:
        with temporary.open("x", encoding="utf-8") as output:
            json.dump(record, output, ensure_ascii=False, allow_nan=False)
        temporary.replace(directory / f"{name}.json")
    finally:
        temporary.unlink(missing_ok=True)


def main():
    started_at = datetime.now(timezone.utc).isoformat()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", choices=MODELS, default="small")
    parser.add_argument("--cache-dir", default=os.environ.get("HF_HUB_CACHE") or DEFAULT_CACHE)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--profile", type=Path)
    source.add_argument("--profile-json", help=argparse.SUPPRESS)
    parser.add_argument("--worker-sha256", help=argparse.SUPPRESS)
    parser.add_argument("--wav", type=Path, help="WAV local. A omissão lê o WAV pelo stdin.")
    parser.add_argument("--reference", type=Path, help="Texto de referência UTF-8 para calcular WER.")
    parser.add_argument("--runs-dir", type=Path, default=Path.home() / ".local/state/maestrini/asr-runs")
    args = parser.parse_args()

    app = args.profile_json is not None
    started = time.perf_counter()
    profile = None
    output = dict.fromkeys(("transcript", "effectiveConfiguration", "runtime", "audioSha256",
                            "modelSha256", "modelRevision", "audioSeconds", "errorCode"))
    status = "Completed"
    wer = None
    try:
        try:
            data = (args.profile_json.encode("utf-8") if app else
                    read_limited(args.profile or Path(__file__).with_name("default-profile.json"), MAX_PROFILE))
            profile = parse_profile(data)
        except (OSError, ValueError) as error:
            raise AsrError("invalidProfile", str(error)) from error
        with contextlib.redirect_stdout(sys.stderr):
            with args.wav.open("rb") if args.wav else contextlib.nullcontext(sys.stdin.buffer) as wav:
                output["transcript"] = transcribe(wav, args.model, args.cache_dir, profile, output)
            if args.reference:
                wer = word_error_rate(read_limited(args.reference, MAX_TEXT).decode("utf-8-sig"), output["transcript"])
    except AsrError as error:
        output["errorCode"] = error.code
        print(str(error), file=sys.stderr)
        status = "Failed"
    except KeyboardInterrupt:
        status = "Cancelled"
    except Exception as error:
        output["errorCode"] = "inferenceFailed"
        status = "Failed"
        print(f"{type(error).__name__}: {error}", file=sys.stderr)

    if output["runtime"] is not None:
        output["runtime"]["workerSha256"] = args.worker_sha256 if app else hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    if not app:
        record = {key: value for key, value in output.items() if key != "transcript"}
        record.update(schemaVersion=1, executionId=str(uuid.uuid4()), source="benchmark", engine="faster-whisper",
                      model=args.model, startedAtUtc=started_at, elapsedMs=(time.perf_counter() - started) * 1000,
                      status=status, profileSource="explicit" if args.profile else "bundled",
                      requestedConfiguration=profile, wordErrorRate=wer)
        save_run(args.runs_dir, record)
        output.update(executionId=record["executionId"], elapsedMs=record["elapsedMs"], status=status, wordErrorRate=wer)
    print(json.dumps(output, ensure_ascii=False, allow_nan=False))
    return 130 if status == "Cancelled" else EXIT_CODES.get(output["errorCode"], 0)


if __name__ == "__main__":
    raise SystemExit(main())
