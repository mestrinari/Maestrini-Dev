"""
CLI de análise musical (100% CPU) para o ecossistema Maestrini Dev / Panda.

Suporta SwiftF0, PESTO, Chordino (via sonic-annotator + nnls-chroma) e BTC (BTC-ISMIR19),
recebendo áudio WAV via stdin (ou --wav) e emitindo um único objeto JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import csv
import io
import json
import math
import os
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Any

SCHEMA_VERSION = "1.0"
DEFAULT_BTC_REPO = "/home/mestrinari/AI-LAB/repos/BTC-ISMIR19"
DEFAULT_BTC_CHECKPOINT = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/BTC/btc_model_large_voca.pt"
DEFAULT_SONIC_ANNOTATOR = "/usr/local/bin/sonic-annotator"
DEFAULT_VAMP_PATH = "/usr/local/lib/vamp"
MAX_FRAME_SAMPLES = 250


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Analisador musical CPU (SwiftF0, PESTO, Chordino, BTC, Basic Pitch)")
    parser.add_argument("--mode", choices=("health", "tuner", "chords", "transcribe", "full"), default="full")
    parser.add_argument("--engines", default="", help="Lista separada por vírgula: swiftf0,pesto,chordino,btc,basic_pitch")
    parser.add_argument("--wav", default="", help="Caminho opcional de WAV; se omitido, lê bytes WAV do stdin")
    parser.add_argument("--btc-repo", default=DEFAULT_BTC_REPO)
    parser.add_argument("--btc-checkpoint", default=DEFAULT_BTC_CHECKPOINT)
    parser.add_argument("--sonic-annotator", default=DEFAULT_SONIC_ANNOTATOR)
    parser.add_argument("--vamp-path", default=DEFAULT_VAMP_PATH)
    return parser.parse_args()


def resolve_requested_engines(mode: str, engines_arg: str) -> set[str]:
    if engines_arg.strip():
        return {part.strip().lower() for part in engines_arg.split(",") if part.strip()}
    if mode == "tuner":
        return {"swiftf0", "pesto"}
    if mode == "chords":
        return {"chordino", "btc"}
    if mode == "transcribe":
        return {"basic_pitch"}
    if mode == "full":
        return {"swiftf0", "pesto", "chordino", "btc", "basic_pitch"}
    return set()


def check_health(args: argparse.Namespace) -> dict[str, Any]:
    versions: dict[str, str] = {"python": sys.version.split()[0]}
    engines: dict[str, bool] = {
        "swiftf0": False,
        "pesto": False,
        "chordino": False,
        "btc": False,
        "basic_pitch": False,
    }
    warnings: list[str] = []

    try:
        import torch
        versions["torch"] = str(torch.__version__)
    except Exception as exc:
        warnings.append(f"PyTorch indisponível: {exc}")

    try:
        import swift_f0  # noqa: F401
        engines["swiftf0"] = True
    except Exception as exc:
        warnings.append(f"SwiftF0 indisponível: {exc}")

    try:
        import pesto  # noqa: F401
        engines["pesto"] = True
    except Exception as exc:
        warnings.append(f"PESTO indisponível: {exc}")

    try:
        import librosa
        versions["librosa"] = str(librosa.__version__)
        btc_repo_ok = Path(args.btc_repo).is_dir() and (Path(args.btc_repo) / "btc_model.py").is_file()
        btc_ckpt_ok = Path(args.btc_checkpoint).is_file()
        engines["btc"] = btc_repo_ok and btc_ckpt_ok
        if not btc_repo_ok:
            warnings.append(f"Repositório BTC não encontrado em {args.btc_repo}")
        if not btc_ckpt_ok:
            warnings.append(f"Checkpoint BTC não encontrado em {args.btc_checkpoint}")
    except Exception as exc:
        warnings.append(f"Librosa/BTC indisponível: {exc}")

    sonic_bin = shutil.which(args.sonic_annotator) or (args.sonic_annotator if os.path.isfile(args.sonic_annotator) else None)
    if sonic_bin:
        env = os.environ.copy()
        env["VAMP_PATH"] = args.vamp_path
        try:
            proc = subprocess.run([sonic_bin, "-l"], env=env, capture_output=True, text=True, timeout=15)
            has_chordino = proc.returncode == 0 and "vamp:nnls-chroma:chordino" in proc.stdout.lower()
            engines["chordino"] = has_chordino
            if not has_chordino:
                warnings.append("sonic-annotator executou, mas o plugin vamp:nnls-chroma:chordino não foi listado.")
        except Exception as exc:
            warnings.append(f"Falha ao consultar sonic-annotator: {exc}")
    else:
        warnings.append(f"sonic-annotator não encontrado em {args.sonic_annotator}")

    try:
        from basic_pitch import ICASSP_2022_MODEL_PATH
        from basic_pitch.inference import predict  # noqa: F401
        onnx_candidate = Path(str(ICASSP_2022_MODEL_PATH) + ".onnx")
        engines["basic_pitch"] = onnx_candidate.is_file() or Path(str(ICASSP_2022_MODEL_PATH)).exists()
    except Exception as exc:
        warnings.append(f"Basic Pitch indisponível: {exc}")

    return {
        "schema_version": SCHEMA_VERSION,
        "ok": any(engines.values()),
        "engines": engines,
        "versions": versions,
        "warnings": warnings,
    }


def load_mono_audio(wav_path: str) -> tuple[Any, int, float]:
    import numpy as np
    import soundfile as sf

    data, sr = sf.read(wav_path, dtype="float32", always_2d=True)
    mono = np.mean(data, axis=1).astype(np.float32)
    duration = float(len(mono) / sr) if sr > 0 else 0.0
    return mono, int(sr), duration


def highpass_filter(mono: Any, sr: int, cutoff_hz: float = 55.0) -> Any:
    import numpy as np
    from scipy.signal import butter, sosfiltfilt

    if len(mono) <= 32 or sr <= cutoff_hz * 2.5:
        return mono
    sos = butter(4, cutoff_hz, btype="highpass", fs=sr, output="sos")
    return sosfiltfilt(sos, mono).astype(np.float32)


def resample_audio(mono: Any, src_sr: int, dst_sr: int) -> Any:
    if src_sr == dst_sr:
        return mono
    try:
        import soxr
        return soxr.resample(mono, src_sr, dst_sr).astype("float32")
    except Exception:
        from scipy.signal import resample_poly
        divisor = math.gcd(src_sr, dst_sr)
        return resample_poly(mono, dst_sr // divisor, src_sr // divisor).astype("float32")


def downsample_frames(frames: list[dict[str, float]], limit: int = MAX_FRAME_SAMPLES) -> list[dict[str, float]]:
    if len(frames) <= limit:
        return frames
    step = len(frames) / limit
    return [frames[int(i * step)] for i in range(limit)]


def summarize_pitch_frames(
    timestamps: list[float],
    pitches: list[float],
    confidences: list[float],
    min_confidence: float = 0.5,
) -> tuple[float | None, float, list[dict[str, float]]]:
    import numpy as np

    valid_pitches: list[float] = []
    valid_confs: list[float] = []
    frames: list[dict[str, float]] = []

    for t, f0, conf in zip(timestamps, pitches, confidences):
        if math.isfinite(f0) and math.isfinite(conf) and f0 > 40.0 and f0 < 2000.0 and conf >= min_confidence:
            valid_pitches.append(float(f0))
            valid_confs.append(float(conf))
            frames.append({
                "time_s": round(float(t), 4),
                "hz": round(float(f0), 3),
                "confidence": round(float(conf), 4),
            })

    if not valid_pitches:
        return None, 0.0, []

    median_hz = float(np.median(valid_pitches))
    mean_conf = float(np.mean(valid_confs))
    return round(median_hz, 3), round(mean_conf, 4), downsample_frames(frames)


def run_swiftf0(filtered_mono: Any, sr: int) -> dict[str, Any]:
    started = time.perf_counter()
    from swift_f0 import SwiftF0

    audio_16k = resample_audio(filtered_mono, sr, 16000)
    detector = SwiftF0()
    res = detector.detect(audio_16k, 16000)

    timestamps = [float(x) for x in res.timestamps]
    pitches = [float(x) for x in res.pitch_hz]
    confs = [float(x) for x in res.confidence]
    median_hz, mean_conf, frames = summarize_pitch_frames(timestamps, pitches, confs, min_confidence=0.5)

    return {
        "engine": "swiftf0",
        "median_hz": median_hz,
        "confidence": mean_conf,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "frames": frames,
    }


def run_pesto(filtered_mono: Any, sr: int) -> dict[str, Any]:
    started = time.perf_counter()
    import torch
    import pesto

    tensor = torch.from_numpy(filtered_mono).unsqueeze(0).to(dtype=torch.float32)
    timesteps, pitch, confidence, _ = pesto.predict(tensor, sr, convert_to_freq=True)

    def to_list(value: Any) -> list[float]:
        if hasattr(value, "detach"):
            value = value.detach().cpu().numpy()
        return [float(x) for x in value.reshape(-1)]

    ts_list = to_list(timesteps)
    # pesto pode retornar timesteps em ms ou s dependendo da versão; se > duração estimada * 2, converte de ms para s
    duration_s = len(filtered_mono) / float(sr) if sr > 0 else 0.0
    if ts_list and duration_s > 0 and ts_list[-1] > duration_s * 5.0:
        ts_list = [t / 1000.0 for t in ts_list]

    median_hz, mean_conf, frames = summarize_pitch_frames(
        ts_list, to_list(pitch), to_list(confidence), min_confidence=0.5
    )

    return {
        "engine": "pesto",
        "median_hz": median_hz,
        "confidence": mean_conf,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "frames": frames,
    }


def merge_chord_events(events: list[tuple[float, str]], total_duration: float) -> list[dict[str, Any]]:
    if not events:
        return []

    events.sort(key=lambda item: item[0])
    segments: list[dict[str, Any]] = []
    for idx, (start, label) in enumerate(events):
        end = events[idx + 1][0] if idx + 1 < len(events) else max(total_duration, start)
        if end <= start:
            continue
        clean_label = label.strip() or "N"
        if segments and segments[-1]["chord"] == clean_label:
            segments[-1]["end"] = round(float(end), 3)
        else:
            segments.append({
                "chord": clean_label,
                "start": round(float(start), 3),
                "end": round(float(end), 3),
            })
    return segments


def run_chordino(wav_path: str, total_duration: float, sonic_bin: str, vamp_path: str) -> dict[str, Any]:
    started = time.perf_counter()
    env = os.environ.copy()
    env["VAMP_PATH"] = vamp_path

    proc = subprocess.run(
        [sonic_bin, "-d", "vamp:nnls-chroma:chordino:simplechord", "-w", "csv", "--csv-stdout", wav_path],
        env=env,
        capture_output=True,
        text=True,
        timeout=120,
    )
    if proc.returncode != 0:
        raise RuntimeError(f"sonic-annotator retornou código {proc.returncode}: {proc.stderr.strip()}")

    events: list[tuple[float, str]] = []
    reader = csv.reader(io.StringIO(proc.stdout))
    for row in reader:
        if len(row) == 2:
            ts_str, label = row[0], row[1]
        elif len(row) >= 3:
            ts_str, label = row[1], row[2]
        else:
            continue
        try:
            events.append((float(ts_str), label))
        except ValueError:
            continue

    return {
        "engine": "chordino",
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "segments": merge_chord_events(events, total_duration),
    }


def run_btc(wav_path: str, total_duration: float, btc_repo: str, btc_checkpoint: str) -> dict[str, Any]:
    started = time.perf_counter()
    import librosa
    import numpy as np
    import torch

    if not hasattr(np, "float"):
        np.float = float  # type: ignore[attr-defined]
    if not hasattr(np, "int"):
        np.int = int  # type: ignore[attr-defined]

    import types
    import yaml

    if btc_repo not in sys.path:
        sys.path.insert(0, btc_repo)

    from btc_model import BTC_model
    from utils.mir_eval_modules import idx2chord, idx2voca_chord

    config_path = Path(btc_repo) / "run_config.yaml"
    with open(config_path, "r", encoding="utf-8") as cfg_file:
        raw_cfg = yaml.safe_load(cfg_file)
    config = types.SimpleNamespace(**raw_cfg)
    large_voca = "large_voca" in Path(btc_checkpoint).name.lower()
    if large_voca:
        config.model["num_chords"] = 170
        idx_map = idx2voca_chord()
    else:
        config.model["num_chords"] = 25
        idx_map = idx2chord

    checkpoint = torch.load(btc_checkpoint, map_location="cpu", weights_only=False)
    mean = checkpoint["mean"]
    std = checkpoint["std"]

    model = BTC_model(config=config.model).to("cpu")
    model.load_state_dict(checkpoint["model"])
    model.eval()

    sr = int(config.mp3["song_hz"])
    hop_length = int(config.feature["hop_length"])
    bins_per_octave = int(config.feature["bins_per_octave"])
    n_bins = int(config.feature["n_bins"])
    timestep = int(config.model["timestep"])

    y, _ = librosa.load(wav_path, sr=sr, mono=True)
    # CQT compatível com librosa >= 0.10 e numpy < 2
    currunt_sec_hz = 0
    feature = np.abs(librosa.cqt(y, sr=sr, hop_length=hop_length, n_bins=n_bins, bins_per_octave=bins_per_octave))
    feature = np.log(feature + 1e-6).T
    feature = (feature - mean) / std
    frame_duration = hop_length / float(sr)

    num_pad = timestep - (feature.shape[0] % timestep) if feature.shape[0] % timestep != 0 else 0
    if num_pad > 0:
        feature = np.pad(feature, ((0, num_pad), (0, 0)), mode="constant", constant_values=0)

    events: list[tuple[float, str]] = []
    prev_chord: int | None = None
    with torch.no_grad():
        for offset in range(0, feature.shape[0], timestep):
            chunk = torch.from_numpy(feature[offset : offset + timestep]).unsqueeze(0).to(dtype=torch.float32)
            attn_out = model.self_attn_layers(chunk)
            prediction = attn_out[0] if isinstance(attn_out, tuple) else attn_out
            out = model.output_layer(prediction)
            first = out[0] if isinstance(out, tuple) else out
            preds = (torch.argmax(first, dim=-1) if first.ndim == 3 else first).squeeze(0).cpu().numpy()
            for local_idx, chord_idx in enumerate(preds):
                global_frame = offset + local_idx
                time_s = global_frame * frame_duration
                if time_s > total_duration + frame_duration:
                    break
                chord_int = int(chord_idx)
                if prev_chord != chord_int:
                    events.append((time_s, idx_map[chord_int]))
                    prev_chord = chord_int

    return {
        "engine": "btc",
        "vocabulary": "170" if large_voca else "25",
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "segments": merge_chord_events(events, total_duration),
    }


def midi_to_note_name(midi: int) -> str:
    names = ("C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B")
    octave = (midi // 12) - 1
    return f"{names[midi % 12]}{octave}"


def run_basic_pitch(wav_path: str) -> dict[str, Any]:
    started = time.perf_counter()
    import contextlib
    from basic_pitch import ICASSP_2022_MODEL_PATH
    from basic_pitch.inference import predict

    onnx_candidate = Path(str(ICASSP_2022_MODEL_PATH) + ".onnx")
    model_path = str(onnx_candidate) if onnx_candidate.is_file() else str(ICASSP_2022_MODEL_PATH)
    with contextlib.redirect_stdout(sys.stderr):
        _, _, note_events = predict(wav_path, model_or_model_path=model_path)

    notes: list[dict[str, Any]] = []
    for event in sorted(note_events, key=lambda item: float(item[0])):
        start_s = float(event[0])
        end_s = float(event[1])
        midi = int(event[2])
        amplitude = float(event[3])
        if end_s <= start_s:
            continue
        notes.append({
            "start": round(start_s, 3),
            "end": round(end_s, 3),
            "midi": midi,
            "note": midi_to_note_name(midi),
            "amplitude": round(amplitude, 4),
        })
        if len(notes) >= 300:
            break

    return {
        "engine": "basic_pitch",
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "notes": notes,
    }


def main() -> int:
    args = parse_args()

    if args.mode == "health":
        print(json.dumps(check_health(args), ensure_ascii=False))
        return 0

    requested = resolve_requested_engines(args.mode, args.engines)
    temp_wav: str | None = None
    try:
        if args.wav:
            wav_path = args.wav
        else:
            wav_bytes = sys.stdin.buffer.read()
            if not wav_bytes:
                raise ValueError("Nenhum byte WAV recebido em stdin.")
            with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as handle:
                handle.write(wav_bytes)
                temp_wav = handle.name
            wav_path = temp_wav

        mono, sr, duration = load_mono_audio(wav_path)
        filtered = highpass_filter(mono, sr)

        warnings: list[str] = []
        pitch_engines: dict[str, Any] = {}
        chord_engines: dict[str, Any] = {}
        transcription_result: dict[str, Any] | None = None

        if "swiftf0" in requested:
            try:
                pitch_engines["swiftf0"] = run_swiftf0(filtered, sr)
            except Exception as exc:
                warnings.append(f"SwiftF0 falhou: {exc}")

        if "pesto" in requested:
            try:
                pitch_engines["pesto"] = run_pesto(filtered, sr)
            except Exception as exc:
                warnings.append(f"PESTO falhou: {exc}")

        if "chordino" in requested:
            try:
                chord_engines["chordino"] = run_chordino(wav_path, duration, args.sonic_annotator, args.vamp_path)
            except Exception as exc:
                warnings.append(f"Chordino falhou: {exc}")

        if "btc" in requested:
            try:
                chord_engines["btc"] = run_btc(wav_path, duration, args.btc_repo, args.btc_checkpoint)
            except Exception as exc:
                warnings.append(f"BTC falhou: {exc}")

        if "basic_pitch" in requested:
            try:
                transcription_result = run_basic_pitch(wav_path)
            except Exception as exc:
                warnings.append(f"Basic Pitch falhou: {exc}")

        payload = {
            "schema_version": SCHEMA_VERSION,
            "sample_rate": sr,
            "duration_s": round(duration, 3),
            "tuner": {"engines": pitch_engines} if pitch_engines else None,
            "chords": {"engines": chord_engines} if chord_engines else None,
            "transcription": transcription_result,
            "warnings": warnings,
        }
        print(json.dumps(payload, ensure_ascii=False))
        return 0
    finally:
        if temp_wav and os.path.exists(temp_wav):
            try:
                os.unlink(temp_wav)
            except OSError:
                pass


if __name__ == "__main__":
    raise SystemExit(main())

