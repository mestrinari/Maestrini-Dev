"""
Executor de benchmark e validação em lote (100% CPU) para o Planejamento 1.

Invoca Tools/MusicAudio/analyze_music.py sobre um conjunto de arquivos WAV (reais ou sintéticos)
para comparar SwiftF0 vs. PESTO (afinação) e Chordino vs. BTC-170 (acordes), além de validar o
modo full via stdin (idêntico à chamada do C# WslMusicAnalysisService).
"""

from __future__ import annotations

import argparse
import json
import math
import subprocess
import sys
from pathlib import Path
from typing import Any

DEFAULT_DATASET = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Datasets/ViolaoTeste"
ANALYZE_SCRIPT = Path(__file__).resolve().with_name("analyze_music.py")
SAMPLE_RATE = 44100

GUITAR_STRINGS = [
    ("E2", 82.41),
    ("A2", 110.00),
    ("D3", 146.83),
    ("G3", 196.00),
    ("B3", 246.94),
    ("E4", 329.63),
]


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Benchmark CLI dos motores SwiftF0, PESTO, Chordino e BTC")
    parser.add_argument("--dataset", default=DEFAULT_DATASET, help="Pasta com os arquivos .wav de teste")
    parser.add_argument("--generate-synthetic", action="store_true",
                        help="Gera os 7 WAVs sintéticos de referência na pasta --dataset (não sobrescreve existentes)")
    parser.add_argument("--force-regenerate", action="store_true",
                        help="Sobrescreve os WAVs sintéticos existentes quando usado com --generate-synthetic")
    parser.add_argument("--engines", default="", help="Subconjunto opcional de motores: swiftf0,pesto,chordino,btc")
    parser.add_argument("--report", default="", help="Caminho opcional para salvar o relatório Markdown")
    return parser.parse_args()


def synth_plucked_note(freq_hz: float, duration_s: float, sr: int = SAMPLE_RATE, amplitude: float = 0.25) -> Any:
    import numpy as np

    n = int(sr * duration_s)
    t = np.linspace(0.0, duration_s, n, endpoint=False, dtype=np.float64)
    signal = np.zeros(n, dtype=np.float64)
    harmonics = [(1, 1.0, 1.8), (2, 0.55, 2.5), (3, 0.30, 3.3), (4, 0.16, 4.2), (5, 0.08, 5.2)]
    attack_len = max(1, int(0.012 * sr))
    envelope_attack = np.linspace(0.0, 1.0, attack_len, dtype=np.float64)

    for order, weight, decay in harmonics:
        if freq_hz * order >= sr * 0.45:
            continue
        partial = weight * np.sin(2.0 * np.pi * freq_hz * order * t) * np.exp(-decay * t)
        signal += partial

    signal[:attack_len] *= envelope_attack
    peak = float(np.max(np.abs(signal))) or 1.0
    return ((signal / peak) * amplitude).astype(np.float32)


def synth_chord(freqs_hz: list[float], duration_s: float, arpeggio_step_s: float = 0.03) -> Any:
    import numpy as np

    total_n = int(SAMPLE_RATE * duration_s)
    mix = np.zeros(total_n, dtype=np.float32)
    for idx, f in enumerate(freqs_hz):
        offset = int(idx * arpeggio_step_s * SAMPLE_RATE)
        if offset >= total_n:
            break
        note = synth_plucked_note(f, (total_n - offset) / float(SAMPLE_RATE), amplitude=0.18)
        mix[offset : offset + len(note)] += note[: total_n - offset]
    peak = float(np.max(np.abs(mix)))
    if peak > 0.9:
        mix = mix * (0.9 / peak)
    return mix


def write_wav_if_missing(path: Path, audio: Any, force: bool = False) -> bool:
    import wave
    import numpy as np

    if path.exists() and not force:
        return False
    sanitized = np.nan_to_num(audio, nan=0.0, posinf=0.99, neginf=-0.99)
    pcm16 = (np.clip(sanitized, -0.99, 0.99) * 32767.0).astype("<i2")
    with wave.open(str(path), "wb") as wav_file:
        wav_file.setnchannels(1)
        wav_file.setsampwidth(2)
        wav_file.setframerate(SAMPLE_RATE)
        wav_file.writeframes(pcm16.tobytes())
    return True


def generate_synthetic_dataset(dataset_dir: Path, force: bool = False) -> list[str]:
    import numpy as np

    dataset_dir.mkdir(parents=True, exist_ok=True)
    silence_1s = np.zeros(SAMPLE_RATE, dtype=np.float32)
    created: list[str] = []

    # 01_cordas_isoladas: E2..E4 com 1 s de silêncio entre cordas
    parts_01 = []
    for _, hz in GUITAR_STRINGS:
        parts_01.append(synth_plucked_note(hz, 1.8))
        parts_01.append(silence_1s)
    if write_wav_if_missing(dataset_dir / "01_cordas_isoladas.wav", np.concatenate(parts_01), force):
        created.append("01_cordas_isoladas.wav")

    # 02_cordas_sequencia: E2..E4 em sequência contínua
    parts_02 = [synth_plucked_note(hz, 1.0) for _, hz in GUITAR_STRINGS]
    if write_wav_if_missing(dataset_dir / "02_cordas_sequencia.wav", np.concatenate(parts_02), force):
        created.append("02_cordas_sequencia.wav")

    # 03_E2_desafinada: E2 -15 cents (~81.70 Hz)
    e2_flat = 82.41 * (2.0 ** (-15.0 / 1200.0))
    if write_wav_if_missing(dataset_dir / "03_E2_desafinada.wav", synth_plucked_note(e2_flat, 2.5), force):
        created.append("03_E2_desafinada.wav")

    # Voicings aproximados de violão
    voicings = {
        "C": [130.81, 164.81, 196.00, 261.63, 329.63],
        "Am": [110.00, 164.81, 220.00, 261.63, 329.63],
        "F": [87.31, 130.81, 174.61, 220.00, 261.63, 349.23],
        "G": [98.00, 123.47, 146.83, 196.00, 246.94, 392.00],
        "G7": [98.00, 123.47, 146.83, 196.00, 246.94, 349.23],
        "Dsus4": [146.83, 220.00, 293.66, 392.00],
        "Em7": [82.41, 123.47, 146.83, 196.00, 246.94, 329.63],
        "Bm": [123.47, 185.00, 246.94, 293.66, 369.99],
    }

    # 04_strumming_C_Am_F_G
    strum = np.concatenate([
        synth_chord(voicings[ch], 2.0, arpeggio_step_s=0.015) for ch in ("C", "Am", "F", "G")
    ])
    if write_wav_if_missing(dataset_dir / "04_strumming_C_Am_F_G.wav", strum, force):
        created.append("04_strumming_C_Am_F_G.wav")

    # 05_dedilhado_C_Am_F_G
    arp = np.concatenate([
        synth_chord(voicings[ch], 2.2, arpeggio_step_s=0.22) for ch in ("C", "Am", "F", "G")
    ])
    if write_wav_if_missing(dataset_dir / "05_dedilhado_C_Am_F_G.wav", arp, force):
        created.append("05_dedilhado_C_Am_F_G.wav")

    # 06_extensoes_G7_Dsus4_Em7
    ext = np.concatenate([
        synth_chord(voicings[ch], 2.2, arpeggio_step_s=0.02) for ch in ("G7", "Dsus4", "Em7")
    ])
    if write_wav_if_missing(dataset_dir / "06_extensoes_G7_Dsus4_Em7.wav", ext, force):
        created.append("06_extensoes_G7_Dsus4_Em7.wav")

    # 07_pestanas_F_Bm
    barre = np.concatenate([
        synth_chord(voicings[ch], 2.2, arpeggio_step_s=0.02) for ch in ("F", "Bm", "F", "Bm")
    ])
    if write_wav_if_missing(dataset_dir / "07_pestanas_F_Bm.wav", barre, force):
        created.append("07_pestanas_F_Bm.wav")

    return created


def closest_string_cents(hz: float | None) -> tuple[str, float | None, bool]:
    if hz is None or hz <= 0:
        return "-", None, False
    best_name, best_target = min(GUITAR_STRINGS, key=lambda item: abs(1200.0 * math.log2(hz / item[1])))
    cents = 1200.0 * math.log2(hz / best_target)
    octave_err = abs(abs(cents) - 1200.0) <= 60.0
    return best_name, round(cents, 1), octave_err


def invoke_analyzer(mode: str, wav_path: Path, engines: str = "", use_stdin: bool = False) -> dict[str, Any]:
    cmd = [sys.executable, str(ANALYZE_SCRIPT), "--mode", mode]
    if engines:
        cmd.extend(["--engines", engines])
    if use_stdin:
        proc = subprocess.run(cmd, input=wav_path.read_bytes(), capture_output=True, timeout=300)
    else:
        cmd.extend(["--wav", str(wav_path)])
        proc = subprocess.run(cmd, capture_output=True, timeout=300)

    try:
        result = json.loads(proc.stdout.decode("utf-8"))
    except (UnicodeError, json.JSONDecodeError) as exc:
        if proc.returncode == 0:
            raise
        raise RuntimeError(f"analyze_music.py falhou ({proc.returncode}): {proc.stderr.decode('utf-8', 'replace')}") from exc
    if proc.returncode != 0:
        detail = " | ".join(result.get("warnings", []))
        raise RuntimeError(f"analyze_music.py falhou ({proc.returncode}): {detail or proc.stderr.decode('utf-8', 'replace')}")
    return result


def format_segments(segments: list[dict[str, Any]]) -> tuple[str, int, int]:
    if not segments:
        return "-", 0, 0
    labels = " → ".join(f"{s['chord']}({s['start']:.1f}-{s['end']:.1f}s)" for s in segments)
    flicker = sum(1 for s in segments if (s["end"] - s["start"]) < 0.25)
    return labels, len(segments), flicker


def main() -> int:
    args = parse_args()
    dataset_dir = Path(args.dataset)
    lines: list[str] = ["# Relatório Benchmark CLI — Áudio Violão (CPU)", ""]

    if args.generate_synthetic:
        created = generate_synthetic_dataset(dataset_dir, force=args.force_regenerate)
        lines.append(f"- Dataset: `{dataset_dir}` (gerados agora: {', '.join(created) if created else 'nenhum novo'})")
    else:
        lines.append(f"- Dataset: `{dataset_dir}`")

    wav_files = sorted(dataset_dir.glob("*.wav"))
    if not wav_files:
        print(f"Nenhum arquivo .wav encontrado em {dataset_dir}. Use --generate-synthetic para gerar o corpus.", file=sys.stderr)
        return 1

    requested_set = {e.strip().lower() for e in args.engines.split(",") if e.strip()} if args.engines else None
    tuner_engines = ",".join([e for e in ("swiftf0", "pesto") if requested_set is None or e in requested_set])
    chord_engines = ",".join([e for e in ("chordino", "btc") if requested_set is None or e in requested_set])

    tuner_wavs = [p for p in wav_files if any(k in p.name.lower() for k in ("corda", "e2", "tuner", "afin"))] or wav_files[:3]
    chord_wavs = [p for p in wav_files if any(k in p.name.lower() for k in ("strum", "dedilh", "extens", "pestan", "chord", "acord"))] or wav_files

    warnings_list: list[str] = []
    if tuner_engines:
        lines.extend(["", "## 1. Afinação Monofônica (SwiftF0 vs. PESTO)", "",
                      "| Arquivo | Motor | Hz | Corda Mais Próxima | Desvio (cents) | Confiança | Latência (ms) | Erro Oitava |",
                      "| :--- | :--- | ---: | :---: | ---: | ---: | ---: | :---: |"])
        for wav in tuner_wavs:
            res = invoke_analyzer("tuner", wav, tuner_engines)
            for w in res.get("warnings", []):
                warnings_list.append(f"[{wav.name}] {w}")
            engines_data = (res.get("tuner") or {}).get("engines", {})
            for name, data in engines_data.items():
                hz = data.get("median_hz")
                s_name, cents, oct_err = closest_string_cents(hz)
                lines.append(
                    f"| `{wav.name}` | {name} | {hz if hz is not None else '-'} | {s_name} | "
                    f"{cents if cents is not None else '-'} | {data.get('confidence', 0.0):.3f} | "
                    f"{data.get('latency_ms', 0.0):.1f} | {'SIM' if oct_err else 'não'} |"
                )

    if chord_wavs and chord_engines:
        lines.extend(["", "## 2. Reconhecimento de Acordes (Chordino vs. BTC)", "",
                      "| Arquivo | Motor | Segmentos | Flicker (<0.25s) | Latência (ms) | Sequência Detectada |",
                      "| :--- | :--- | ---: | ---: | ---: | :--- |"])
        for wav in chord_wavs:
            res = invoke_analyzer("chords", wav, chord_engines)
            for w in res.get("warnings", []):
                warnings_list.append(f"[{wav.name}] {w}")
            engines_data = (res.get("chords") or {}).get("engines", {})
            for name, data in engines_data.items():
                seq, count, flicker = format_segments(data.get("segments", []))
                lines.append(
                    f"| `{wav.name}` | {name} | {count} | {flicker} | {data.get('latency_ms', 0.0):.1f} | {seq} |"
                )

    smoke_wav = chord_wavs[0] if chord_wavs else wav_files[0]
    full_res = invoke_analyzer("full", smoke_wav, args.engines, use_stdin=True)
    for w in full_res.get("warnings", []):
        warnings_list.append(f"[full-stdin] {w}")
    lines.extend([
        "",
        "## 3. Smoke Test `--mode full` via `stdin`",
        "",
        f"- Arquivo: `{smoke_wav.name}` | Duração: `{full_res.get('duration_s')} s` | Warnings: `{len(full_res.get('warnings', []))}`",
    ])
    if warnings_list:
        lines.extend(["", "## Avisos", ""])
        lines.extend(f"- {w}" for w in warnings_list)

    report = "\n".join(lines) + "\n"
    print(report)
    if args.report:
        Path(args.report).write_text(report, encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

