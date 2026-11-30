"""Measure integrated loudness and digital sample peak on a canonical WAV."""

import argparse
from importlib import metadata
import json
import math
from pathlib import Path
import sys
import warnings


def describe():
    result = {"python": sys.version}
    missing = []
    for name in ("numpy", "scipy", "soundfile", "pyloudnorm"):
        try:
            result[name] = metadata.version(name)
        except metadata.PackageNotFoundError:
            missing.append(name)
    if missing:
        raise SystemExit(f"Dependências ausentes: {', '.join(missing)}. Python: {sys.executable}")
    return result


def measure(audio):
    import pyloudnorm
    import soundfile as sf

    samples, sample_rate = sf.read(audio, dtype="float32", always_2d=True)
    duration = len(samples) / sample_rate
    peak = max(abs(float(samples.min(initial=0))), abs(float(samples.max(initial=0))))
    integrated = None
    if peak > 0 and duration >= 0.4:
        # The BS.1770 gate can exclude every block for audio below the noise floor.
        with warnings.catch_warnings():
            warnings.filterwarnings("ignore", message="divide by zero encountered in log10", category=RuntimeWarning)
            lufs = float(pyloudnorm.Meter(sample_rate).integrated_loudness(samples))
        if math.isfinite(lufs):
            integrated = lufs

    return {"schemaVersion": 1, "durationSeconds": duration, "integratedLufs": integrated,
            "samplePeakDbfs": 20 * math.log10(peak) if peak > 0 else None}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    options = parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--describe", action="store_true")
    options.add_argument("--audio", type=Path)
    args = parser.parse_args()
    result = describe() if args.describe else measure(args.audio)
    print(json.dumps(result, allow_nan=False, sort_keys=True))


if __name__ == "__main__":
    main()
