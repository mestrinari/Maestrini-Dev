"""
CLI de download de áudio via URL (yt-dlp + ffmpeg) para envio ao separador de stems (Demucs).

Usa o venv /home/mestrinari/AI-LAB/venvs/audio-stems e emite um único JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import contextlib
import json
import shutil
import sys
import time
from pathlib import Path
from typing import Any

SCHEMA_VERSION = "1.0"


class _StderrLogger:
    def debug(self, msg: str) -> None:
        if msg:
            print(msg, file=sys.stderr)

    def info(self, msg: str) -> None:
        if msg:
            print(msg, file=sys.stderr)

    def warning(self, msg: str) -> None:
        if msg:
            print(msg, file=sys.stderr)

    def error(self, msg: str) -> None:
        if msg:
            print(msg, file=sys.stderr)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Downloader de áudio por URL para stems (yt-dlp + ffmpeg)")
    parser.add_argument("--mode", choices=("health", "download"), default="download")
    parser.add_argument("--url", default="", help="URL http(s) do vídeo/áudio")
    parser.add_argument("--output-dir", default="", help="Pasta WSL de saída para o .wav")
    return parser.parse_args()


def check_health() -> dict[str, Any]:
    versions: dict[str, str] = {"python": sys.version.split()[0]}
    warnings: list[str] = []
    ok = True

    try:
        import yt_dlp
        versions["yt_dlp"] = str(yt_dlp.version.__version__)
    except Exception as exc:
        ok = False
        warnings.append(f"yt-dlp indisponível: {exc}")

    ffmpeg_path = shutil.which("ffmpeg")
    if ffmpeg_path:
        versions["ffmpeg"] = ffmpeg_path
    else:
        ok = False
        warnings.append("ffmpeg não encontrado no PATH do WSL.")

    return {
        "schema_version": SCHEMA_VERSION,
        "ok": ok,
        "versions": versions,
        "warnings": warnings,
    }


def _validate_url(url: str) -> str:
    cleaned = url.strip()
    if not cleaned or any(ch.isspace() or ord(ch) < 32 for ch in cleaned):
        raise ValueError("Informe uma URL válida sem espaços ou quebras de linha.")
    lower = cleaned.lower()
    if not (lower.startswith("http://") or lower.startswith("https://")):
        raise ValueError("A URL deve começar com http:// ou https://.")
    return cleaned


def run_download(url: str, output_dir: str) -> dict[str, Any]:
    cleaned_url = _validate_url(url)
    if not output_dir:
        raise ValueError("--output-dir é obrigatório no modo download.")
    if not shutil.which("ffmpeg"):
        raise RuntimeError("ffmpeg não encontrado no WSL. Instale com: sudo apt install ffmpeg")

    import yt_dlp

    out_dir = Path(output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    started = time.perf_counter()

    ydl_opts = {
        "format": "ba/b",
        "noplaylist": True,
        "windowsfilenames": True,
        "outtmpl": str(out_dir / "%(title).120B [%(id)s].%(ext)s"),
        "postprocessors": [
            {
                "key": "FFmpegExtractAudio",
                "preferredcodec": "wav",
                "preferredquality": "192",
            }
        ],
        "quiet": True,
        "noprogress": True,
        "logger": _StderrLogger(),
    }

    with contextlib.redirect_stdout(sys.stderr):
        with yt_dlp.YoutubeDL(ydl_opts) as ydl:
            info = ydl.extract_info(cleaned_url, download=True)
            prepared = Path(ydl.prepare_filename(info))

    wav_path = prepared.with_suffix(".wav")
    if not wav_path.is_file():
        video_id = str(info.get("id") or "")
        candidates = sorted(
            out_dir.glob(f"*{video_id}*.wav") if video_id else out_dir.glob("*.wav"),
            key=lambda p: p.stat().st_mtime,
            reverse=True,
        )
        if not candidates:
            raise RuntimeError("yt-dlp concluiu sem gerar o arquivo .wav esperado.")
        wav_path = candidates[0]

    return {
        "schema_version": SCHEMA_VERSION,
        "title": str(info.get("title") or wav_path.stem),
        "wsl_path": str(wav_path),
        "duration_seconds": float(info.get("duration") or 0.0),
        "source_url": cleaned_url,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
    }


def main() -> int:
    args = parse_args()
    if args.mode == "health":
        print(json.dumps(check_health(), ensure_ascii=False))
        return 0

    result = run_download(args.url, args.output_dir)
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        print(f"Erro no download de áudio por URL: {exc}", file=sys.stderr)
        raise SystemExit(1)

