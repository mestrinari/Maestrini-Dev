"""Local CPU adapter for Beat This!; pipeline policy lives in the .NET caller."""

import argparse
from contextlib import redirect_stdout
from importlib import metadata
import json
from pathlib import Path
import sys


def describe(mode, dbn=False):
    packages = ["beat-this", "numpy", "torch", "torchaudio", "einops",
                "rotary-embedding-torch", "soxr", "soundfile"]
    if mode == "hpss":
        packages.extend(["librosa", "scipy", "numba"])
    if dbn:
        packages.append("madmom")
    result = {"python": sys.version, **{name: metadata.version(name) for name in packages}}
    if not dbn:
        try:
            result["madmom"] = metadata.version("madmom")
        except metadata.PackageNotFoundError:
            pass
    return result


def load_local_model(checkpoint, dbn=False):
    from beat_this.inference import Audio2Beats

    # Open the file ourselves so a missing path cannot trigger the upstream downloader.
    with checkpoint.open("rb") as weights:
        return Audio2Beats(checkpoint_path=weights, device="cpu", float16=False, dbn=dbn)


def check_checkpoint(checkpoint):
    load_local_model(checkpoint)
    return {"schemaVersion": 1, "device": "cpu", "beatThisVersion": metadata.version("beat-this"),
            "torchVersion": metadata.version("torch")}


def track(audio, checkpoint, mode, dbn=False):
    import soundfile as sf
    signal, sample_rate = sf.read(audio, dtype="float32", always_2d=True)
    if mode == "hpss":
        import librosa
        _, signal = librosa.effects.hpss(signal.mean(axis=1))

    predict = load_local_model(checkpoint, dbn=dbn)
    # Audio2Beats returns (beats, downbeats), as does the upstream postprocessor.
    beats, downbeats = predict(signal, sample_rate)
    duration = len(signal) / sample_rate
    beat_times = sorted({float(t) for t in beats if 0 <= t < duration})
    strong_times = sorted(set(map(float, downbeats)).intersection(beat_times))
    return {"schemaVersion": 1, "source": mode, "durationSeconds": duration,
            "beats": beat_times, "downbeats": strong_times}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("direct", "hpss"), required=True)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--describe", action="store_true")
    action.add_argument("--check-checkpoint", action="store_true")
    action.add_argument("--audio", type=Path)
    parser.add_argument("--checkpoint", type=Path)
    parser.add_argument("--config-json", default="")
    args = parser.parse_args()
    cfg = json.loads(args.config_json) if args.config_json and args.config_json.strip() else {}
    if not isinstance(cfg, dict):
        raise ValueError("config-json deve ser um objeto JSON.")
    if args.describe:
        with redirect_stdout(sys.stderr):
            result = describe(args.mode, dbn=bool(cfg.get("dbn", False)))
    else:
        if not args.checkpoint or not args.checkpoint.is_file():
            parser.error("Informe um checkpoint local do Beat This!.")
        if args.audio is not None and not args.audio.is_file():
            parser.error("Informe um arquivo de áudio local.")
        checkpoint = args.checkpoint.resolve()
        with redirect_stdout(sys.stderr):
            result = (check_checkpoint(checkpoint) if args.check_checkpoint
                      else track(args.audio, checkpoint, args.mode, dbn=bool(cfg.get("dbn", False))))
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
