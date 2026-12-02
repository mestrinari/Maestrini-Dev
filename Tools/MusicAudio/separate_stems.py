"""
CLI de separação de instrumentos (Demucs v4, 100% CPU) para o ecossistema Maestrini Dev / Panda.

Usa o venv isolado /home/mestrinari/AI-LAB/venvs/audio-stems e armazena modelos em TORCH_HOME.
Emite um único objeto JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import contextlib
import json
import os
import sys
import time
from pathlib import Path
from typing import Any

SCHEMA_VERSION = "1.0"
DEFAULT_CACHE_DIR = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/Demucs"


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Separador de stems musicais Demucs CPU")
    parser.add_argument("--mode", choices=("health", "separate"), default="separate")
    parser.add_argument("--input", default="", help="Caminho WSL do áudio de entrada (.wav, .mp3, .flac)")
    parser.add_argument("--output-dir", default="", help="Pasta WSL de saída para os stems")
    parser.add_argument("--model", choices=("htdemucs_6s", "htdemucs"), default="htdemucs_6s")
    parser.add_argument("--cache-dir", default=DEFAULT_CACHE_DIR)
    parser.add_argument("--config-json", default="")
    return parser.parse_args()


def check_health() -> dict[str, Any]:
    versions: dict[str, str] = {"python": sys.version.split()[0]}
    warnings: list[str] = []
    demucs_ok = False

    try:
        import torch
        versions["torch"] = str(torch.__version__)
    except Exception as exc:
        warnings.append(f"PyTorch indisponível: {exc}")

    try:
        import demucs.separate  # noqa: F401
        demucs_ok = True
    except Exception as exc:
        warnings.append(f"Demucs indisponível: {exc}")

    return {
        "schema_version": SCHEMA_VERSION,
        "ok": demucs_ok,
        "versions": versions,
        "warnings": warnings,
    }


def run_separate(input_path: str, output_dir: str, model: str, cfg: dict[str, Any] | None = None) -> dict[str, Any]:
    src = Path(input_path)
    if not src.is_file():
        raise FileNotFoundError(f"Arquivo de entrada não encontrado no WSL: {input_path}")

    out_root = Path(output_dir)
    out_root.mkdir(parents=True, exist_ok=True)

    started = time.perf_counter()
    from demucs.separate import main as demucs_main

    cfg = cfg or {}
    shifts = str(int(cfg.get("shifts", 1)))
    overlap = str(float(cfg.get("overlap", 0.25)))
    demucs_args = ["-n", model, "-d", "cpu", "--shifts", shifts, "--overlap", overlap]
    if cfg.get("segment") is not None:
        demucs_args.extend(["--segment", str(int(cfg["segment"]))])
    demucs_args.extend(["-o", str(out_root), str(src)])
    with contextlib.redirect_stdout(sys.stderr):
        demucs_main(demucs_args)

    track_dir = out_root / model / src.stem
    stems: list[dict[str, str]] = []
    if track_dir.is_dir():
        for wav in sorted(track_dir.glob("*.wav")):
            stems.append({
                "name": wav.stem,
                "wsl_path": str(wav),
            })

    if not stems:
        raise RuntimeError(f"Demucs concluiu sem gerar arquivos .wav em {track_dir}")

    return {
        "schema_version": SCHEMA_VERSION,
        "model": model,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "output_dir": str(track_dir),
        "stems": stems,
        "warnings": [],
    }


def main() -> int:
    args = parse_args()
    os.environ["TORCH_HOME"] = args.cache_dir
    Path(args.cache_dir).mkdir(parents=True, exist_ok=True)

    if args.mode == "health":
        print(json.dumps(check_health(), ensure_ascii=False))
        return 0

    if not args.input or not args.output_dir:
        raise ValueError("--input e --output-dir são obrigatórios no modo separate.")

    cfg = json.loads(args.config_json) if args.config_json and args.config_json.strip() else {}
    print(json.dumps(run_separate(args.input, args.output_dir, args.model, cfg), ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

