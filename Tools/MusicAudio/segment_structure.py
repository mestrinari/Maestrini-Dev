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


def segment(audio):
    import numpy as np
    import librosa
    import soundfile as sf
    from msaf.algorithms.foote.config import config
    from msaf.algorithms.foote.segmenter import Segmenter

    with sf.SoundFile(audio) as wave:
        duration = wave.frames / wave.samplerate
        signal, sample_rate = librosa.load(wave, sr=22050, mono=True)

    boundaries = []
    descriptors = []
    if duration >= 8 and float(np.max(np.abs(signal), initial=0)) >= 1e-4:
        hop = 4096  # ~186 ms per feature frame; bounds Foote's quadratic matrix.
        features = librosa.feature.mfcc(y=signal, sr=sample_rate, hop_length=hop, n_mfcc=13)[1:].T
        if np.max(np.ptp(features, axis=0), initial=0) > 1e-5:
            # Supply features directly to MSAF; this does not write its global feature files.
            adapter = Segmenter(SimpleNamespace(audio_file=str(audio)), features=SimpleNamespace(features=features),
                                **{**config, "M_gaussian": 24, "m_median": 3, "L_peaks": 20})
            indices, _ = adapter.processFlat()
            internal = [int(index) for index in indices[1:-1]
                        if 0 < int(index) * hop / sample_rate < duration]
            boundaries = [index * hop / sample_rate for index in internal]
            if internal:
                scale = np.maximum(np.std(features, axis=0), 2.0)
                frames = [0, *internal, len(features)]
                for start, end in zip(frames, frames[1:]):
                    # Keep the signature away from uncertain transition frames.
                    trim = min(3, (end - start - 1) // 3)
                    stable = features[start + trim:end - trim] / scale
                    descriptor = np.concatenate((stable.mean(axis=0), stable.std(axis=0)))
                    descriptors.append([round(float(value), 6) for value in descriptor])

    return {"schemaVersion": 2, "engine": "msaf-foote", "durationSeconds": duration,
            "boundaries": boundaries, "descriptors": descriptors}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    options = parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--describe", action="store_true")
    options.add_argument("--audio", type=Path)
    args = parser.parse_args()
    with redirect_stdout(sys.stderr):
        result = describe() if args.describe else segment(args.audio)
    print(json.dumps(result, allow_nan=False, separators=(",", ":"), sort_keys=True))


if __name__ == "__main__":
    main()
