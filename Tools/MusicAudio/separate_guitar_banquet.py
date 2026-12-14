"""Optional BANQUET audition on an excerpt, using the official local inference entry point."""
import argparse
from contextlib import redirect_stderr, redirect_stdout
import math
import os
import resource
from pathlib import Path
import sys
import tempfile
import time

def _configure_runtime_env(threads):
    value = str(threads)
    for variable in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS"):
        os.environ[variable] = value
    os.environ.update(CUDA_VISIBLE_DEVICES="", HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1")


def _load_audio_deps():
    import numpy as np
    import soundfile as sf
    from separate_guitar_timbres import check_ranges, read_frames
    return np, sf, check_ranges, read_frames


def blocked_download(url, *_args, **_kwargs):
    name = url.split("?")[0].rsplit("/", 1)[-1]
    raise RuntimeError(f"Peso auxiliar local ausente: {name}. Preencha o cache do PyTorch/PaSST antes de rodar.")


def load_backend(repo, work, threads, hop):
    os.environ["CONFIG_ROOT"] = str(repo / "config")
    sys.path.insert(0, str(repo))
    import torch
    from omegaconf import OmegaConf

    torch.hub.download_url_to_file = blocked_download
    torch.set_num_threads(threads)
    from train import _load_config, inference_byoq

    config = _load_config(str(repo / "expt/bandit-everything-test.yml"))
    # Six-second Hann windows still overlap by 50%, with fewer CPU inference steps.
    config.data.inference_kwargs.hop_size_seconds = hop
    path = work / "cpu-preview.yml"
    OmegaConf.save(config, path)
    return inference_byoq, path


def read_query(audio, bounds):
    np, _sf, _check_ranges, read_frames = _load_audio_deps()
    start, end = (round(value * audio.samplerate) for value in bounds)
    samples = read_frames(audio, start, end - start)
    if float(np.mean(samples ** 2)) < 1e-10:
        raise ValueError("Uma das referências BANQUET está silenciosa.")
    return stereo(samples)


def stereo(samples):
    np, _sf, _check_ranges, _read_frames = _load_audio_deps()
    return np.repeat(samples, 2, axis=1) if samples.shape[1] == 1 else samples


def write_aligned(path, audio, position, estimate):
    np, sf, _check_ranges, _read_frames = _load_audio_deps()
    with sf.SoundFile(path, "w", audio.samplerate, audio.channels, format="WAV", subtype="FLOAT") as output:
        silence = np.zeros((65536, audio.channels), dtype=np.float32)
        while output.tell() < position:
            output.write(silence[:min(position - output.tell(), len(silence))])
        output.write(estimate)
        remaining = len(audio) - output.tell()
        while remaining > 0:
            block = min(remaining, len(silence))
            output.write(silence[:block])
            remaining -= block


def separate(path, output, repo, checkpoint, references, start, duration, backend=load_backend, threads=2, hop=3):
    if not 1 <= threads <= 8 or hop not in (1.5, 3):
        raise ValueError("BANQUET requer de 1 a 8 threads e salto de 1,5 ou 3 s.")
    _configure_runtime_env(threads)
    np, sf, check_ranges, read_frames = _load_audio_deps()
    if not (repo / "train.py").is_file() or not (repo / "expt/bandit-everything-test.yml").is_file():
        raise ValueError("Repositório BANQUET ausente ou incompatível. Confira MAESTRINI_BANQUET_REPO.")
    if not checkpoint.is_file():
        raise ValueError("Checkpoint BANQUET ausente. Confira MAESTRINI_BANQUET_CHECKPOINT.")

    with sf.SoundFile(path) as audio, tempfile.TemporaryDirectory(dir=output) as temp:
        if audio.channels not in (1, 2) or not 8000 <= audio.samplerate <= 96000:
            raise ValueError("BANQUET requer WAV mono ou estéreo de 8 a 96 kHz.")
        check_ranges(audio, references[:2], references[2:])
        if not math.isfinite(start) or not math.isfinite(duration) or start < 0 or not 1 <= duration <= 30:
            raise ValueError("Escolha um início válido e uma duração entre 1 e 30 s.")
        position = round(start * audio.samplerate)
        if position >= len(audio):
            raise ValueError("O trecho BANQUET começa após o fim do WAV.")
        count = min(round(duration * audio.samplerate), len(audio) - position)
        work = Path(temp)
        model_sr = 44100
        segment = stereo(read_frames(audio, position, count))
        if audio.samplerate != model_sr:
            from scipy.signal import resample_poly
            gcd = math.gcd(audio.samplerate, model_sr)
            segment_model = resample_poly(segment, model_sr // gcd, audio.samplerate // gcd, axis=0).astype(np.float32)
        else:
            segment_model = segment
        # The upstream chunker uses reflection padding and needs a minimum input length.
        padded = np.pad(segment_model, ((0, max(0, (22 if hop == 3 else 30) * model_sr - len(segment_model))), (0, 0)))
        mixture = work / "mixture.wav"
        sf.write(mixture, padded, model_sr, subtype="FLOAT")
        with open(os.devnull, "w") as quiet, redirect_stdout(quiet), redirect_stderr(quiet):
            infer, config = backend(repo, work, threads, hop)
            for index, bounds in enumerate((references[:2], references[2:])):
                query = work / "query.wav"
                estimate_path = work / "estimate.wav"
                q_audio = read_query(audio, bounds)
                if audio.samplerate != model_sr:
                    from scipy.signal import resample_poly
                    gcd = math.gcd(audio.samplerate, model_sr)
                    q_audio = resample_poly(q_audio, model_sr // gcd, audio.samplerate // gcd, axis=0).astype(np.float32)
                sf.write(query, q_audio, model_sr, subtype="FLOAT")
                infer(ckpt_path=str(checkpoint), input_path=str(mixture), query_path=str(query),
                      output_path=str(estimate_path), config_path=str(config), use_cuda=False, batch_size=1)
                estimate, rate = sf.read(estimate_path, dtype="float32", always_2d=True)
                if rate != model_sr or estimate.shape[1] != 2 or abs(len(estimate) - len(padded)) > 4:
                    raise ValueError("O BANQUET retornou um WAV com formato ou duração inesperada.")
                estimate = estimate[:len(segment_model)]
                if audio.samplerate != model_sr:
                    from scipy.signal import resample_poly
                    gcd = math.gcd(model_sr, audio.samplerate)
                    estimate = resample_poly(estimate, audio.samplerate // gcd, model_sr // gcd, axis=0).astype(np.float32)
                estimate = estimate[:count]
                if len(estimate) < count:
                    estimate = np.pad(estimate, ((0, count - len(estimate)), (0, 0)))
                if not np.isfinite(estimate).all():
                    raise ValueError("O BANQUET retornou amostras inválidas.")
                if audio.channels == 1:
                    estimate = estimate.mean(axis=1, keepdims=True)
                write_aligned(output / ("guitarra-a.wav" if index == 0 else "guitarra-b.wav"), audio, position, estimate)
                estimate_path.unlink()
        return len(audio)


if __name__ == "__main__":
    import json
    parser = argparse.ArgumentParser()
    parser.add_argument("input", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--checkpoint", type=Path, required=True)
    parser.add_argument("--references", type=float, nargs=4, required=True)
    parser.add_argument("--preview", type=float, nargs=2, required=True)
    parser.add_argument("--threads", type=int, default=2)
    parser.add_argument("--hop", type=float, default=3)
    args = parser.parse_args()
    if not 1 <= args.threads <= 8:
        sys.exit("BANQUET requer de 1 a 8 threads e salto de 1,5 ou 3 s.")
    _configure_runtime_env(args.threads)
    began = time.monotonic()
    try:
        _np, sf, _check_ranges, _read_frames = _load_audio_deps()
        frames = separate(args.input, args.output, args.repo, args.checkpoint, args.references, *args.preview, threads=args.threads, hop=args.hop)
        print(json.dumps({"schemaVersion": 1, "frames": frames, "seconds": time.monotonic() - began,
                          "peakRamMiB": resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / 1024,
                          "preview": args.preview, "references": args.references, "threads": args.threads, "hop": args.hop, "checkpoint": args.checkpoint.name}))
    except Exception as error:
        sys.exit(str(error))
