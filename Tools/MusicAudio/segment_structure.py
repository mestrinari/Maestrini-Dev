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
    if duration >= 8 and float(np.max(np.abs(signal), initial=0)) >= 1e-4:
        hop = 4096  # ~186 ms per feature frame; bounds Foote's quadratic matrix.
        features = librosa.feature.mfcc(y=signal, sr=sample_rate, hop_length=hop, n_mfcc=13)[1:].T
        if np.max(np.ptp(features, axis=0), initial=0) > 1e-5:
            # Supply features directly to MSAF; this does not write its global feature files.
            adapter = Segmenter(SimpleNamespace(audio_file=str(audio)), features=SimpleNamespace(features=features),
                                **{**config, "M_gaussian": 24, "m_median": 3, "L_peaks": 20})
            indices, _ = adapter.processFlat()
            boundaries = [int(index) * hop / sample_rate for index in indices[1:-1]]

    return {"schemaVersion": 1, "engine": "msaf-foote", "durationSeconds": duration, "boundaries": boundaries}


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
