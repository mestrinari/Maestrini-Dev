"""Local CPU adapter for Beat This!; pipeline policy lives in the .NET caller."""

import argparse
from contextlib import redirect_stdout
from importlib import metadata
import json
from pathlib import Path
import sys


def describe(mode):
    packages = ["beat-this", "numpy", "torch", "torchaudio", "einops",
                "rotary-embedding-torch", "soxr", "soundfile"]
    if mode == "hpss":
        packages.extend(["librosa", "scipy", "numba"])
    return {"python": sys.version, **{name: metadata.version(name) for name in packages}}


def track(audio, checkpoint, mode):
    import soundfile as sf
    from beat_this.inference import Audio2Beats

    signal, sample_rate = sf.read(audio, dtype="float32", always_2d=True)
    if mode == "hpss":
        import librosa
        _, signal = librosa.effects.hpss(signal.mean(axis=1))

    predict = Audio2Beats(checkpoint_path=str(checkpoint), device="cpu", float16=False, dbn=False)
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
    parser.add_argument("--describe", action="store_true")
    parser.add_argument("--audio", type=Path)
    parser.add_argument("--checkpoint", type=Path)
    args = parser.parse_args()
    if args.describe:
        result = describe(args.mode)
    else:
        if not args.audio or not args.audio.is_file():
            parser.error("Provide a local audio file.")
        if not args.checkpoint or not args.checkpoint.is_file():
            parser.error("Provide a local Beat This! checkpoint.")
        with redirect_stdout(sys.stderr):
            result = track(args.audio, args.checkpoint.resolve(), args.mode)
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
