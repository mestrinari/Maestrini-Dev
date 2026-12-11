"""CPU-only guided separation of a guitar WAV using two reference regions."""
import argparse
import json
import math
import os
import sys
from pathlib import Path

# Bound BLAS concurrency in the local worker, independently of the UI.
for variable in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS"):
    os.environ[variable] = "1"

import numpy as np
import soundfile as sf
from scipy.fft import irfft, rfft

FFT = 2048
HOP = 512
BATCH = 64
WINDOW = np.hanning(FFT).astype(np.float32)
EPS = 1e-8


def read_frames(audio, first, count):
    left = max(0, -first)
    start = max(0, first)
    audio.seek(min(start, len(audio)))
    samples = audio.read(count - left, dtype="float32", always_2d=True)
    if not np.isfinite(samples).all():
        raise ValueError("O WAV contém amostras inválidas.")
    return np.pad(samples, ((left, count - left - len(samples)), (0, 0)))


def spectra(audio, first, count):
    samples = read_frames(audio, first, (count - 1) * HOP + FFT)
    frames = np.lib.stride_tricks.sliding_window_view(samples, FFT, axis=0)[::HOP]
    return rfft(frames * WINDOW, axis=-1)


def magnitude(values):
    # Energy across channels preserves material that would cancel in a mono downmix.
    return np.sqrt(np.mean(np.abs(values) ** 2, axis=1)).T


def signature(audio, start, end):
    first = round(start * audio.samplerate)
    frames = max(1, (round(end * audio.samplerate) - first - FFT) // HOP + 1)
    return magnitude(spectra(audio, first, frames))


def unit(values):
    return values / np.maximum(np.linalg.norm(values, axis=0), EPS)


def dictionary(values):
    energy = np.linalg.norm(values, axis=0)
    active = values[:, energy > max(EPS, float(energy.max()) * 0.04)]
    if active.shape[1] < 4:
        raise ValueError("Uma referência está silenciosa ou tem pouco áudio útil.")
    data = unit(active)
    count = min(4, data.shape[1])
    basis = np.maximum(data[:, np.linspace(0, data.shape[1] - 1, count, dtype=int)].copy(), EPS)
    weights = np.ones((count, data.shape[1]), dtype=np.float32)
    for _ in range(24):
        weights *= (basis.T @ data) / np.maximum((basis.T @ basis) @ weights, EPS)
        basis *= (data @ weights.T) / np.maximum(basis @ (weights @ weights.T), EPS)
        basis = unit(basis)
    return basis


def check_ranges(audio, a, b):
    duration = len(audio) / audio.samplerate
    for start, end in (a, b):
        if (not math.isfinite(start) or not math.isfinite(end)
                or not 0 <= start < end <= duration or not 0.5 <= end - start <= 8):
            raise ValueError("Cada referência precisa ter entre 0,5 e 8 s dentro do WAV.")
    if max(a[0], b[0]) < min(a[1], b[1]):
        raise ValueError("Escolha referências A e B sem sobreposição.")


def suggest(audio):
    duration = len(audio) / audio.samplerate
    length = 1.5
    count = min(160, int(duration / length))
    if count < 4:
        return {"schemaVersion": 1, "references": None}
    starts = np.linspace(0, duration - length, count)
    profiles, levels = [], []
    for start in starts:
        values = signature(audio, start, start + length)
        levels.append(float(np.linalg.norm(values)))
        profiles.append(np.mean(unit(values), axis=1))
    profiles = unit(np.stack(profiles, axis=1))
    levels = np.asarray(levels)
    active = levels > max(EPS, levels.max() * 0.12)
    indexes = np.flatnonzero(active)
    if len(indexes) < 4:
        return {"schemaVersion": 1, "references": None}

    similarity = profiles[:, indexes].T @ profiles[:, indexes]
    a, b = np.unravel_index(np.argmin(similarity), similarity.shape)
    groups = similarity[:, a] > similarity[:, b]
    between = similarity[a, b]
    # Both patterns need independent supporting windows. A distant outlier alone is insufficient.
    supported_a = groups & (similarity[:, a] > max(0.70, between + 0.15))
    supported_b = ~groups & (similarity[:, b] > max(0.70, between + 0.15))
    if between > 0.78 or min(supported_a.sum(), supported_b.sum()) < 2:
        return {"schemaVersion": 1, "references": None}
    a, b = sorted((float(starts[indexes[a]]), float(starts[indexes[b]])))
    if b < a + length:
        return {"schemaVersion": 1, "references": None}
    return {"schemaVersion": 1, "references": [a, a + length, b, min(duration, b + length)]}


def separate(audio, original, out_a, out_b, a, b, iterations=18, smoothing=0.25, mask_power=2):
    if not (6 <= iterations <= 48 and 0 <= smoothing <= 0.9 and 1 <= mask_power <= 3):
        raise ValueError("Ajustes da máscara guiada fora dos limites.")
    check_ranges(audio, a, b)
    ref_a, ref_b = (signature(audio, *ref) for ref in (a, b))
    if float(unit(ref_a.mean(axis=1)) @ unit(ref_b.mean(axis=1))) > 0.985:
        raise ValueError("As referências têm espectros muito parecidos. Escolha trechos mais distintos.")
    basis_a, basis_b = dictionary(ref_a), dictionary(ref_b)
    basis = np.concatenate((basis_a, basis_b), axis=1)
    gram = basis.T @ basis
    accum = np.zeros((FFT, audio.channels), dtype=np.float32)
    norm = np.zeros(FFT, dtype=np.float32)
    window_squared = WINDOW ** 2
    previous = None
    first = HOP - FFT
    pending_a, pending_b = [], []
    while first < len(audio):
        count = min(BATCH, (len(audio) - first + HOP - 1) // HOP)
        spec = spectra(audio, first, count)
        values = magnitude(spec)
        projected = basis.T @ values
        weights = np.maximum(projected, EPS)
        for _ in range(iterations):
            weights *= projected / np.maximum(gram @ weights, EPS)
        split = basis_a.shape[1]
        estimate_a = (basis_a @ weights[:split]) ** mask_power
        estimate_b = (basis_b @ weights[split:]) ** mask_power
        total = estimate_a + estimate_b
        masks = np.divide(estimate_a, total, out=np.full_like(total, 0.5), where=total > EPS)
        for index in range(count):
            mask = masks[:, index]
            if previous is not None:
                mask = (1 - smoothing) * mask + smoothing * previous
            previous = mask
            frame = irfft(spec[index] * mask, n=FFT, axis=-1).T
            accum += frame * WINDOW[:, None]
            norm += window_squared
            begin = max(0, -first)
            end = min(HOP, len(audio) - first)
            if begin < end:
                part = accum[begin:end] / np.maximum(norm[begin:end, None], EPS)
                raw = original.read(end - begin, dtype="float32", always_2d=True)
                pending_a.append(part)
                pending_b.append(raw - part)
            accum[:-HOP] = accum[HOP:]
            accum[-HOP:] = 0
            norm[:-HOP] = norm[HOP:]
            norm[-HOP:] = 0
            first += HOP
        if pending_a:
            out_a.write(np.concatenate(pending_a))
            out_b.write(np.concatenate(pending_b))
            pending_a.clear()
            pending_b.clear()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("suggest", "separate"))
    parser.add_argument("input", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--references", type=float, nargs=4)
    parser.add_argument("--iterations", type=int, default=18)
    parser.add_argument("--smoothing", type=float, default=0.25)
    parser.add_argument("--mask-power", type=float, default=2)
    args = parser.parse_args()
    with sf.SoundFile(args.input) as audio:
        if audio.channels not in (1, 2) or not 8000 <= audio.samplerate <= 96000 or not len(audio):
            raise ValueError("Use um WAV mono ou estéreo de 8 a 96 kHz.")
        if args.mode == "suggest":
            print(json.dumps(suggest(audio)))
            return
        if args.output is None or args.references is None:
            parser.error("separate requer --output e --references")
        a, b = args.references[:2], args.references[2:]
        with (sf.SoundFile(args.input) as original,
              sf.SoundFile(args.output / "guitarra-a.wav", "w", audio.samplerate, audio.channels,
                           format="WAV", subtype="FLOAT") as out_a,
              sf.SoundFile(args.output / "guitarra-b.wav", "w", audio.samplerate, audio.channels,
                           format="WAV", subtype="FLOAT") as out_b):
            separate(audio, original, out_a, out_b, a, b, args.iterations, args.smoothing, args.mask_power)
        print(json.dumps({"schemaVersion": 1, "frames": len(audio)}))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, sf.LibsndfileError) as error:
        sys.exit(str(error))
