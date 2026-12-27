"""
CLI de separação de instrumentos (Demucs v4, 100% CPU) para o ecossistema Maestrini Dev / Panda.

Usa o venv isolado /home/mestrinari/AI-LAB/venvs/audio-stems e armazena modelos em TORCH_HOME.
Emite um único objeto JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import contextlib
import hashlib
from importlib import metadata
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
    parser.add_argument("--mode", choices=("health", "identity", "separate"), default="separate")
    parser.add_argument("--input", default="", help="Caminho WSL do áudio de entrada (.wav, .mp3, .flac)")
    parser.add_argument("--output-dir", default="", help="Pasta WSL de saída para os stems")
    parser.add_argument("--model", choices=("htdemucs_6s", "htdemucs", "htdemucs_ft"), default="htdemucs_6s")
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


CHECKPOINT_FILES = {
    "htdemucs": "955717e8-8726e21a.th",
    "htdemucs_6s": "5c90dfd2-34c22ccb.th",
    "htdemucs_ft": "f7e0c4bc-ba3fe64a.th",
}
FT_CHECKPOINT_FILES = ("f7e0c4bc-ba3fe64a.th", "d12395a8-e57c48e6.th", "92cfc3b6-ef3bcb9c.th", "04573f0d-f3cf25b2.th")


class MissingDemucsWeights(FileNotFoundError):
    pass


def local_weights(model: str, configured_hub: Path) -> Path:
    home_cache = Path.home() / ".cache"
    xdg_cache = Path(os.environ.get("XDG_CACHE_HOME") or home_cache).expanduser()
    hubs = dict.fromkeys((configured_hub, configured_hub.parent, xdg_cache / "torch" / "hub",
                          home_cache / "torch" / "hub"))
    candidates = [hub / "checkpoints" / CHECKPOINT_FILES[model] for hub in hubs]
    for path in candidates:
        required = [path.parent / name for name in FT_CHECKPOINT_FILES] if model == "htdemucs_ft" else [path]
        if all(item.is_file() and item.stat().st_size > 0 for item in required):
            return path

    # Current Demucs releases use the official Hugging Face safetensors bags.
    # Resolve only existing cache entries here; preparing a model is a separate action.
    try:
        from huggingface_hub import hf_hub_download
        repos = {"htdemucs": "HTDemucs", "htdemucs_6s": "HTDemucs-6s", "htdemucs_ft": "HTDemucs-ft"}
        yaml_path = Path(hf_hub_download(f"adefossez/{repos[model]}", f"{model}.yaml", local_files_only=True))
        names = FT_CHECKPOINT_FILES if model == "htdemucs_ft" else (CHECKPOINT_FILES[model],)
        cached = [Path(hf_hub_download(f"adefossez/{repos[model]}", name.split('-')[0] + '.safetensors', local_files_only=True)) for name in names]
        if yaml_path.is_file() and all(path.is_file() and path.stat().st_size > 0 for path in cached):
            return cached[0]
    except (ImportError, OSError, KeyError):
        pass

    raise MissingDemucsWeights(
        f"Pesos locais de {model} ausentes: {', '.join(FT_CHECKPOINT_FILES) if model == 'htdemucs_ft' else CHECKPOINT_FILES[model]}. "
        f"Coloque o arquivo em {candidates[0].parent} ou no cache padrão do PyTorch no WSL."
    )


def describe_identity(weights_path: Path) -> dict[str, str]:
    digest = hashlib.sha256()
    if weights_path.suffix == '.safetensors':
        paths = sorted([*weights_path.parent.glob('*.safetensors'), *weights_path.parent.glob('*.yaml')])
    else:
        paths = [weights_path.parent / name for name in FT_CHECKPOINT_FILES] if weights_path.name == FT_CHECKPOINT_FILES[0] else [weights_path]
    for path in paths:
        with path.open("rb") as weights:
            for block in iter(lambda: weights.read(1024 * 1024), b""):
                digest.update(block)
    return {"weights_sha256": digest.hexdigest(), "worker_sha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
            "demucs": metadata.version("demucs"), "torch": metadata.version("torch"),
            "torchaudio": metadata.version("torchaudio"), "python": sys.version.split()[0]}


def run_separate(input_path: str, output_dir: str, model: str, weights: Path, cfg: dict[str, Any] | None = None) -> dict[str, Any]:
    src = Path(input_path)
    if not src.is_file():
        raise FileNotFoundError(f"Arquivo de entrada não encontrado no WSL: {input_path}")

    out_root = Path(output_dir)
    out_root.mkdir(parents=True, exist_ok=True)

    started = time.perf_counter()
    from torch.hub import set_dir
    from demucs.separate import main as demucs_main

    cfg = cfg or {}
    shifts = str(int(cfg.get("shifts", 1)))
    overlap = str(float(cfg.get("overlap", 0.25)))
    demucs_args = ["-n", model, "-d", "cpu", "--shifts", shifts, "--overlap", overlap]
    segment = cfg.get("segment")
    if segment is not None:
        if type(segment) is not int or not 5 <= segment <= 7:
            raise ValueError("HTDemucs: use segment inteiro de 5 a 7 segundos ou o valor automático.")
        demucs_args.extend(["--segment", str(segment)])
    demucs_args.extend(["-o", str(out_root), str(src)])
    # RemoteRepo usa o diretório hub ativo para resolver checkpoints já presentes.
    if weights.suffix == '.th':
        set_dir(str(weights.parent.parent))
    os.environ['HF_HUB_OFFLINE'] = '1'
    previous_tqdm_disable = os.environ.get("TQDM_DISABLE")
    os.environ["TQDM_DISABLE"] = "1"
    try:
        with contextlib.redirect_stdout(sys.stderr):
            demucs_main(demucs_args)
    finally:
        if previous_tqdm_disable is None:
            os.environ.pop("TQDM_DISABLE", None)
        else:
            os.environ["TQDM_DISABLE"] = previous_tqdm_disable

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
    os.environ['HF_HUB_OFFLINE'] = '1'
    os.environ["TORCH_HOME"] = args.cache_dir
    Path(args.cache_dir).mkdir(parents=True, exist_ok=True)

    if args.mode == "health":
        print(json.dumps(check_health(), ensure_ascii=False))
        return 0

    try:
        weights = local_weights(args.model, Path(args.cache_dir) / "hub")
    except MissingDemucsWeights as error:
        print(error, file=sys.stderr)
        return 1

    if args.mode == "identity":
        print(json.dumps(describe_identity(weights), sort_keys=True))
        return 0

    if not args.input or not args.output_dir:
        raise ValueError("--input e --output-dir são obrigatórios no modo separate.")

    cfg = json.loads(args.config_json) if args.config_json and args.config_json.strip() else {}
    print(json.dumps(run_separate(args.input, args.output_dir, args.model, weights, cfg), ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

