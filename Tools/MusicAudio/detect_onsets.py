"""CPU signal adapter: extract onset times from canonical WAV audio."""

import argparse
from importlib import metadata
import json
from pathlib import Path
import sys


def detect(audio):
    import numpy as np
    from scipy.signal import butter, find_peaks, sosfilt
    import soundfile as sf

    with sf.SoundFile(audio) as source:
        sample_rate = source.samplerate
        hop = round(sample_rate * 0.005)
        highpass = butter(2, 80, btype="highpass", fs=sample_rate, output="sos")
        state = np.zeros((len(highpass), 2, source.channels))
        energy = []
        for samples in source.blocks(blocksize=hop * 2000, dtype="float32", always_2d=True):
            filtered, state = sosfilt(highpass, samples, axis=0, zi=state)
            remainder = -len(filtered) % hop
            if remainder:
                filtered = np.pad(filtered, ((0, remainder), (0, 0)))
            windows = filtered.reshape(-1, hop, source.channels)
            energy.extend(np.sqrt(np.mean(windows ** 2, axis=(1, 2))))
        duration = source.frames / sample_rate

    energy = np.asarray(energy)
    novelty = np.maximum(0, np.diff(energy, prepend=0))
    peak = float(novelty.max(initial=0))
    prominence = max(0.0003, peak * 0.06)
    peaks, _ = find_peaks(np.pad(novelty, 1), distance=max(1, round(0.04 * sample_rate / hop)),
                          prominence=prominence)
    onsets = [(int(index) - 1) * hop / sample_rate for index in peaks]
    return {"schemaVersion": 1, "durationSeconds": duration,
            "onsets": [time for time in onsets if 0 <= time < duration]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    options = parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--describe", action="store_true")
    options.add_argument("--audio", type=Path)
    args = parser.parse_args()
    if args.describe:
        result = {"python": sys.version}
        missing = []
        for name in ("numpy", "scipy", "soundfile"):
            try:
                result[name] = metadata.version(name)
            except metadata.PackageNotFoundError:
                missing.append(name)
        if missing:
            parser.exit(2, f"Dependências ausentes: {', '.join(missing)}. Python: {sys.executable}\n")
    else:
        result = detect(args.audio)
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
