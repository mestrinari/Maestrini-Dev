"""CPU adapter for proposing change points on a cleaned BPM curve."""
import json
import sys


def main():
    try:
        import numpy as np
        import ruptures
    except ImportError as error:
        raise SystemExit(f"Instale ruptures e suas dependências no Python {sys.executable}: {error}") from error

    request = json.load(sys.stdin)
    bpms = np.asarray(request["bpms"], dtype=float)
    seconds = np.asarray(request["seconds"], dtype=float)
    minimum = int(request["minimumSegmentIntervals"])
    penalty = float(request.get("penalty", 0.002))
    if minimum < 1 or len(bpms) != len(seconds) or len(bpms) < 2 * minimum:
        print('{"schemaVersion":1,"breakpoints":[]}')
        return
    if not (np.isfinite(bpms).all() and np.isfinite(seconds).all()):
        raise ValueError("bpms e seconds devem ser finitos.")
    span = float(seconds[-1] - seconds[0])
    median_bpm = float(np.median(bpms))
    if span <= 0 or median_bpm <= 0:
        print('{"schemaVersion":1,"breakpoints":[]}')
        return

    normalized_time = (seconds - seconds[0]) / span
    normalized_bpm = bpms / median_bpm
    signal = np.column_stack((normalized_bpm, np.ones_like(bpms), normalized_time))
    # Bound the candidate grid on long tracks while keeping beat precision on short inputs.
    jump = min(minimum, max(1, len(bpms) // 500))
    algorithm = ruptures.Binseg(model="linear", min_size=minimum, jump=jump)
    boundaries = algorithm.fit(signal).predict(pen=penalty)
    print(json.dumps({"schemaVersion": 1, "breakpoints": [int(i) for i in boundaries[:-1]]}))


if __name__ == "__main__":
    main()
