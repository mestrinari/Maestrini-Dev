"""CPU signal adapter: extract onset times from canonical WAV audio."""

import argparse
from importlib import metadata
import json
from pathlib import Path
import sys


def detect(audio, cfg=None):
    import numpy as np
    from scipy.signal import butter, find_peaks, sosfilt
    import soundfile as sf

    cfg = cfg or {}
    highpass_hz = float(cfg.get("highpass_hz", 80))
    prominence_ratio = float(cfg.get("prominence_ratio", 0.06))
    min_distance_s = float(cfg.get("min_distance_ms", 40.0)) / 1000.0

    with sf.SoundFile(audio) as source:
        sample_rate = source.samplerate
        if sample_rate <= 0 or source.frames <= 0:
            return {"schemaVersion": 1, "durationSeconds": 0.0, "onsets": []}
        if highpass_hz >= sample_rate / 2:
            raise ValueError("highpass_hz deve ser menor que metade da taxa de amostragem.")
        hop = max(1, round(sample_rate * 0.005))
        highpass = butter(2, highpass_hz, btype="highpass", fs=sample_rate, output="sos")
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
    prominence = max(0.0003, peak * prominence_ratio)
    peaks, _ = find_peaks(np.pad(novelty, 1), distance=max(1, round(min_distance_s * sample_rate / hop)),
                          prominence=prominence)
    onsets = [(int(index) - 1) * hop / sample_rate for index in peaks]
    return {"schemaVersion": 1, "durationSeconds": duration,
            "onsets": [time for time in onsets if 0 <= time < duration]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    options = parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--describe", action="store_true")
    options.add_argument("--audio", type=Path)
    parser.add_argument("--config-json", default="")
    args = parser.parse_args()
    cfg = json.loads(args.config_json) if args.config_json and args.config_json.strip() else {}
    if not isinstance(cfg, dict):
        raise ValueError("config-json deve ser um objeto JSON.")
    from contextlib import redirect_stdout
    with redirect_stdout(sys.stderr):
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
            result = detect(args.audio, cfg)
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
