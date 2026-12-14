"""CPU adapter for MSAF Foote structural boundary estimates."""

import argparse
from contextlib import redirect_stdout
from importlib import metadata
import json
from pathlib import Path
import sys
from types import SimpleNamespace


def describe():
    result = {"python": sys.version}
    missing = []
    for name in ("msaf", "numpy", "scipy", "librosa", "soundfile"):
        try:
            result[name] = metadata.version(name)
        except metadata.PackageNotFoundError:
            missing.append(name)
    if missing:
        raise SystemExit(f"Dependências ausentes: {', '.join(missing)}. Python: {sys.executable}")
    return result


def segment(audio, cfg=None):
    import numpy as np
    import librosa
    import soundfile as sf
    from msaf.algorithms.foote.config import config
    from msaf.algorithms.foote.segmenter import Segmenter

    cfg = cfg or {}
    m_gaussian = int(cfg.get("gaussian_kernel", 24))
    m_median = int(cfg.get("median_filter", 3))
    l_peaks = int(cfg.get("peak_distance", 20))

    with sf.SoundFile(audio) as wave:
        duration = wave.frames / wave.samplerate if wave.samplerate > 0 else 0.0
        if duration < 8:
            return {"schemaVersion": 2, "engine": "msaf-foote", "durationSeconds": duration,
                    "boundaries": [], "descriptors": []}
        signal, sample_rate = librosa.load(wave, sr=22050, mono=True)

    boundaries = []
    descriptors = []
    if duration >= 8 and float(np.max(np.abs(signal), initial=0)) >= 1e-4:
        hop = 4096  # ~186 ms per feature frame; bounds Foote's quadratic matrix.
        features = librosa.feature.mfcc(y=signal, sr=sample_rate, hop_length=hop, n_mfcc=13)[1:].T
        if np.max(np.ptp(features, axis=0), initial=0) > 1e-5:
            # Supply features directly to MSAF; this does not write its global feature files.
            m_gaussian = max(2, min(m_gaussian, max(2, len(features) - 1)))
            l_peaks = max(2, min(l_peaks, max(2, len(features) - 1)))
            adapter = Segmenter(SimpleNamespace(audio_file=str(audio)), features=SimpleNamespace(features=features),
                                **{**config, "M_gaussian": m_gaussian, "m_median": m_median, "L_peaks": l_peaks})
            indices, _ = adapter.processFlat()
            internal = sorted({int(index) for index in indices[1:-1]
                               if 0 < int(index) < len(features) and 0 < int(index) * hop / sample_rate < duration})
            boundaries = [index * hop / sample_rate for index in internal]
            if internal:
                scale = np.maximum(np.std(features, axis=0), 2.0)
                frames = [0, *internal, len(features)]
                for start, end in zip(frames, frames[1:]):
                    # Keep the signature away from uncertain transition frames.
                    trim = max(0, min(3, (end - start - 1) // 3))
                    stable = features[start + trim:end - trim] / scale
                    if len(stable) == 0:
                        stable = features[start:end] / scale
                    descriptor = np.concatenate((stable.mean(axis=0), stable.std(axis=0)))
                    descriptors.append([round(float(value), 6) for value in descriptor])

    return {"schemaVersion": 2, "engine": "msaf-foote", "durationSeconds": duration,
            "boundaries": boundaries, "descriptors": descriptors}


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
    with redirect_stdout(sys.stderr):
        result = describe() if args.describe else segment(args.audio, cfg)
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
