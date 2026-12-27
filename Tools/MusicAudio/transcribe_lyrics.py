"""
CLI de reconhecimento e alinhamento fino de letras (Karaokê palavra por palavra)
para o canal de voz separado pelo Demucs no ecossistema Maestrini Dev / Panda.

Usa o venv /home/mestrinari/AI-LAB/venvs/ia-base (CPU, faster-whisper + wav2vec2 CTC).
Emite um único objeto JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import contextlib
import difflib
import json
import math
import os
import re
import sys
import time
import unicodedata
from pathlib import Path
from typing import Any

SCHEMA_VERSION = "1.0"
DEFAULT_CACHE_DIR = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace"
SAMPLE_RATE = 16000

WHISPER_REPOS: dict[str, str] = {
    "large-v3": "Systran/faster-whisper-large-v3",
    "large-v3-turbo": "mobiuslabsgmbh/faster-whisper-large-v3-turbo",
    "medium": "Systran/faster-whisper-medium",
    "small": "Systran/faster-whisper-small",
    "base": "Systran/faster-whisper-base",
}

CTC_REPOS: dict[str, str] = {
    "pt": "jonatasgrosman/wav2vec2-large-xlsr-53-portuguese",
    "en": "facebook/wav2vec2-base-960h",
    "es": "jonatasgrosman/wav2vec2-large-xlsr-53-spanish",
}
DEFAULT_CTC_REPO = "facebook/wav2vec2-base-960h"


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Reconhecimento e alinhamento de letras para karaokê")
    parser.add_argument("--mode", choices=("health", "transcribe", "align", "syllables"), default="transcribe")
    parser.add_argument("--input", default="", help="Caminho WSL do áudio de voz (.wav, .mp3, .flac)")
    parser.add_argument("--model", choices=tuple(WHISPER_REPOS.keys()), default="large-v3")
    parser.add_argument("--language", default="auto", help="Código ISO do idioma (pt, en, es) ou auto")
    parser.add_argument("--cache-dir", default=DEFAULT_CACHE_DIR)
    parser.add_argument("--lyrics-file", default="", help="Arquivo UTF-8 com a letra para alinhamento (--mode align)")
    parser.add_argument("--no-ctc-align", action="store_true", help="Desativa refinamento wav2vec2 CTC")
    parser.add_argument("--allow-download", action="store_true", help="Permite baixar modelos ausentes do cache")
    return parser.parse_args()


def _detect_cached_models(cache_dir: Path) -> list[str]:
    if not cache_dir.is_dir():
        return []
    cached: list[str] = []
    for name, repo in WHISPER_REPOS.items():
        folder = cache_dir / f"models--{repo.replace('/', '--')}"
        if folder.is_dir():
            cached.append(name)
    for lang, repo in CTC_REPOS.items():
        folder = cache_dir / f"models--{repo.replace('/', '--')}"
        if folder.is_dir():
            cached.append(f"ctc:{lang}")
    return cached


def check_health(cache_dir: Path) -> dict[str, Any]:
    versions: dict[str, str] = {"python": sys.version.split()[0]}
    warnings: list[str] = []
    ok = True

    for module_name in ("faster_whisper", "torch", "transformers", "numpy", "pyphen"):
        try:
            mod = __import__(module_name)
            versions[module_name] = str(getattr(mod, "__version__", "ok"))
        except Exception as exc:
            ok = False
            warnings.append(f"{module_name} indisponível: {exc}")

    return {
        "schema_version": SCHEMA_VERSION,
        "ok": ok,
        "versions": versions,
        "cached_models": _detect_cached_models(cache_dir),
        "warnings": warnings,
    }


def _decode_audio(input_path: str) -> tuple[Any, float]:
    src = Path(input_path)
    if not src.is_file():
        raise FileNotFoundError(f"Áudio de voz não encontrado no WSL: {input_path}")
    from faster_whisper.audio import decode_audio

    audio = decode_audio(str(src), sampling_rate=SAMPLE_RATE)
    duration = float(len(audio)) / float(SAMPLE_RATE)
    return audio, duration


def _normalize_language(lang: str | None) -> str:
    if not lang:
        return "auto"
    code = lang.strip().lower()
    if code in ("", "auto"):
        return "auto"
    return code.split("-")[0]


def _pick_ctc_repo(language: str) -> str:
    return CTC_REPOS.get(_normalize_language(language), DEFAULT_CTC_REPO)


def _strip_accents_if_needed(text: str, vocab: dict[str, int]) -> str:
    upper = text.upper()
    lower = text.lower()
    has_upper = any("A" <= k <= "Z" for k in vocab)
    has_lower = any("a" <= k <= "z" for k in vocab)
    if has_upper and not has_lower:
        candidate = upper
    elif has_lower and not has_upper:
        candidate = lower
    else:
        candidate = text

    out_chars: list[str] = []
    for ch in candidate:
        if ch in vocab:
            out_chars.append(ch)
        else:
            decomposed = unicodedata.normalize("NFD", ch)
            base = "".join(c for c in decomposed if unicodedata.category(c) != "Mn")
            for b in base:
                if b in vocab:
                    out_chars.append(b)
                elif b.lower() in vocab:
                    out_chars.append(b.lower())
                elif b.upper() in vocab:
                    out_chars.append(b.upper())
    return "".join(out_chars)


def _compute_ctc_emissions(
    audio: Any,
    processor: Any,
    model: Any,
    chunk_seconds: float = 30.0,
) -> tuple[Any, float]:
    """Calcula log-probabilidades CTC em blocos para manter uso de RAM baixo em CPU."""
    import numpy as np
    import torch

    total_samples = len(audio)
    if total_samples == 0:
        return np.zeros((0, 1), dtype=np.float32), 0.0

    chunk_samples = int(chunk_seconds * SAMPLE_RATE)
    emission_parts: list[Any] = []

    model.eval()
    with torch.inference_mode():
        for start in range(0, total_samples, chunk_samples):
            chunk = audio[start : min(total_samples, start + chunk_samples)]
            if len(chunk) < int(0.05 * SAMPLE_RATE):
                continue
            inputs = processor(chunk, sampling_rate=SAMPLE_RATE, return_tensors="pt", padding=False)
            logits = model(inputs.input_values).logits
            log_probs = torch.log_softmax(logits, dim=-1)[0].cpu().numpy()
            emission_parts.append(log_probs)

    if not emission_parts:
        return np.zeros((0, 1), dtype=np.float32), 0.0

    emissions = np.concatenate(emission_parts, axis=0)
    duration = float(total_samples) / float(SAMPLE_RATE)
    return emissions, duration


def _viterbi_ctc_align(
    emissions: Any,
    tokens: list[int],
    blank_id: int,
) -> list[tuple[int, int, float]] | None:
    """Alinha sequência de token IDs às emissões CTC via Viterbi.

    Retorna lista de (start_frame, end_frame, avg_prob) por token em `tokens`.
    """
    import numpy as np

    num_frames = emissions.shape[0]
    num_tokens = len(tokens)
    if num_frames == 0 or num_tokens == 0 or num_frames < num_tokens:
        return None

    # Constrói sequência expandida com blanks: [b, t0, b, t1, b, ...]
    ext_len = 2 * num_tokens + 1
    ext_tokens = [blank_id] * ext_len
    for i, tok in enumerate(tokens):
        ext_tokens[2 * i + 1] = tok

    # The score and backtracking matrices allocate twelve bytes per state.
    max_alignment_bytes = 256 * 1024 * 1024
    if num_frames * ext_len * 12 > max_alignment_bytes:
        raise ValueError("Alinhamento muito longo. Divida o áudio e a letra em trechos menores.")

    neg_inf = -1e9
    trellis = np.full((num_frames, ext_len), neg_inf, dtype=np.float64)
    back = np.zeros((num_frames, ext_len), dtype=np.int32)

    trellis[0, 0] = float(emissions[0, blank_id])
    trellis[0, 1] = float(emissions[0, ext_tokens[1]])

    for t in range(1, num_frames):
        em_t = emissions[t]
        prev = trellis[t - 1]
        for s in range(ext_len):
            tok = ext_tokens[s]
            best_score = prev[s]
            best_prev = s

            if s > 0 and prev[s - 1] > best_score:
                best_score = prev[s - 1]
                best_prev = s - 1

            # Pode pular o blank intermediário se os dois tokens forem diferentes
            if s > 1 and tok != blank_id and tok != ext_tokens[s - 2]:
                if prev[s - 2] > best_score:
                    best_score = prev[s - 2]
                    best_prev = s - 2

            trellis[t, s] = best_score + float(em_t[tok])
            back[t, s] = best_prev

    # Estado final pode ser o último token ou o blank final
    last_s = ext_len - 1 if trellis[num_frames - 1, ext_len - 1] >= trellis[num_frames - 1, ext_len - 2] else ext_len - 2
    if trellis[num_frames - 1, last_s] <= neg_inf / 2:
        return None

    path = [0] * num_frames
    curr = last_s
    for t in range(num_frames - 1, -1, -1):
        path[t] = curr
        if t > 0:
            curr = int(back[t, curr])

    # Extrai span [start_frame, end_frame] para cada estado de token ímpar (2*i + 1)
    token_spans: list[tuple[int, int, float]] = []
    frame_idx = 0
    for i in range(num_tokens):
        target_state = 2 * i + 1
        while frame_idx < num_frames and path[frame_idx] < target_state:
            frame_idx += 1
        start_f = frame_idx
        probs: list[float] = []
        while frame_idx < num_frames and path[frame_idx] == target_state:
            probs.append(math.exp(float(emissions[frame_idx, tokens[i]])))
            frame_idx += 1
        end_f = max(start_f + 1, frame_idx)
        conf = sum(probs) / len(probs) if probs else 0.0
        token_spans.append((start_f, end_f, conf))

    return token_spans


def _align_words_in_emissions(
    words_text: list[str],
    emissions: Any,
    offset_seconds: float,
    window_duration: float,
    vocab: dict[str, int],
    blank_id: int,
    word_delimiter_id: int | None,
) -> list[tuple[float, float, float]] | None:
    """Alinha uma lista de palavras às emissões CTC de uma janela de áudio."""
    if not words_text or emissions.shape[0] == 0 or window_duration <= 0:
        return None

    token_ids: list[int] = []
    word_token_ranges: list[tuple[int, int] | None] = []

    for idx, word in enumerate(words_text):
        cleaned = _strip_accents_if_needed(word, vocab)
        char_ids = [vocab[c] for c in cleaned if c in vocab and c != "|"]
        if not char_ids:
            word_token_ranges.append(None)
            continue
        if idx > 0 and word_delimiter_id is not None and token_ids:
            token_ids.append(word_delimiter_id)
        start_tok = len(token_ids)
        token_ids.extend(char_ids)
        end_tok = len(token_ids)
        word_token_ranges.append((start_tok, end_tok))

    if not token_ids:
        return None

    spans = _viterbi_ctc_align(emissions, token_ids, blank_id)
    if spans is None:
        return None

    num_frames = emissions.shape[0]
    sec_per_frame = window_duration / float(num_frames)
    results: list[tuple[float, float, float]] = []
    last_end = offset_seconds

    for idx, tok_range in enumerate(word_token_ranges):
        if tok_range is None:
            start_s = last_end
            end_s = min(offset_seconds + window_duration, start_s + 0.15)
            results.append((start_s, end_s, 0.0))
            last_end = end_s
            continue
        t0, t1 = tok_range
        f_start = spans[t0][0]
        f_end = spans[t1 - 1][1]
        confs = [spans[k][2] for k in range(t0, t1)]
        avg_conf = sum(confs) / len(confs) if confs else 0.0

        start_s = max(last_end, offset_seconds + f_start * sec_per_frame)
        end_s = max(start_s + 0.02, offset_seconds + f_end * sec_per_frame)
        end_s = min(offset_seconds + window_duration, end_s)
        if end_s < start_s:
            end_s = start_s
        results.append((round(start_s, 3), round(end_s, 3), round(avg_conf, 3)))
        last_end = end_s

    return results


def _estimate_ctc_tokens(
    words_text: list[str],
    vocab: dict[str, int],
    word_delimiter_id: int | None,
) -> int:
    total = 0
    has_prev = False
    for word in words_text:
        cleaned = _strip_accents_if_needed(word, vocab)
        char_count = sum(1 for c in cleaned if c in vocab and c != "|")
        if char_count == 0:
            continue
        if has_prev and word_delimiter_id is not None:
            total += 1
        total += char_count
        has_prev = True
    return total


def _decode_greedy_ctc_words(
    emissions: Any,
    vocab: dict[str, int],
    blank_id: int,
    word_delimiter_id: int | None,
) -> list[tuple[str, int, int]]:
    num_frames = int(emissions.shape[0])
    if num_frames == 0:
        return []
    id_to_char = {idx: ch for ch, idx in vocab.items()}
    best_ids = emissions.argmax(axis=-1).tolist()

    words: list[tuple[str, int, int]] = []
    cur_chars: list[str] = []
    cur_start: int | None = None
    cur_end: int = 0
    prev_id: int | None = None

    for frame_idx, tok_id in enumerate(best_ids):
        if tok_id == prev_id:
            if cur_start is not None and tok_id != blank_id and tok_id != word_delimiter_id:
                cur_end = frame_idx + 1
            continue
        prev_id = tok_id
        if tok_id == blank_id:
            continue
        if word_delimiter_id is not None and tok_id == word_delimiter_id:
            if cur_chars and cur_start is not None:
                words.append(("".join(cur_chars), cur_start, cur_end))
            cur_chars = []
            cur_start = None
            continue
        ch = id_to_char.get(tok_id, "")
        if not ch or ch == "|":
            continue
        if cur_start is None:
            cur_start = frame_idx
        cur_chars.append(ch)
        cur_end = frame_idx + 1

    if cur_chars and cur_start is not None:
        words.append(("".join(cur_chars), cur_start, cur_end))
    return words


def _align_words_chunked(
    words_text: list[str],
    emissions: Any,
    offset_seconds: float,
    window_duration: float,
    vocab: dict[str, int],
    blank_id: int,
    word_delimiter_id: int | None,
    max_trellis_bytes: int = 64 * 1024 * 1024,
) -> list[tuple[float, float, float]] | None:
    """Alinha palavras às emissões CTC usando âncoras lexicais e subdivisão recursiva para caber no orçamento de RAM."""
    if not words_text or emissions.shape[0] == 0 or window_duration <= 0:
        return None

    num_frames = int(emissions.shape[0])
    sec_per_frame = window_duration / float(num_frames)
    est_tokens = _estimate_ctc_tokens(words_text, vocab, word_delimiter_id)
    if est_tokens == 0:
        return None

    if num_frames * (2 * max(1, est_tokens) + 1) * 12 <= max_trellis_bytes:
        return _align_words_in_emissions(
            words_text, emissions, offset_seconds, window_duration, vocab, blank_id, word_delimiter_id
        )

    def _distribute_fallback(
        sub_count: int, f0: int, f1: int, min_start_sec: float
    ) -> list[tuple[float, float, float]]:
        win_start = max(min_start_sec, offset_seconds + f0 * sec_per_frame)
        win_end = max(win_start + 0.02 * sub_count, offset_seconds + f1 * sec_per_frame)
        step = (win_end - win_start) / float(max(1, sub_count))
        out: list[tuple[float, float, float]] = []
        for idx in range(sub_count):
            st = win_start + idx * step
            en = max(st + 0.02, win_start + (idx + 1) * step)
            out.append((round(st, 3), round(en, 3), 0.0))
        return out

    def _align_range(
        w0: int, w1: int, f0: int, f1: int, min_start_sec: float
    ) -> list[tuple[float, float, float]]:
        sub_words = words_text[w0:w1]
        count = len(sub_words)
        if count == 0:
            return []
        f0 = max(0, min(num_frames - 1, f0))
        f1 = max(f0 + 1, min(num_frames, f1))
        sub_tokens = max(1, _estimate_ctc_tokens(sub_words, vocab, word_delimiter_id))
        row_bytes = 12 * (2 * sub_tokens + 1)
        sub_frames = f1 - f0

        if count == 1 and sub_frames * row_bytes > max_trellis_bytes:
            max_frames = max(2, max_trellis_bytes // max(1, row_bytes))
            f1 = min(num_frames, f0 + max_frames)
            sub_frames = f1 - f0

        if sub_frames * row_bytes <= max_trellis_bytes:
            sub_offset = offset_seconds + f0 * sec_per_frame
            sub_dur = sub_frames * sec_per_frame
            aligned = _align_words_in_emissions(
                sub_words, emissions[f0:f1], sub_offset, sub_dur, vocab, blank_id, word_delimiter_id
            )
            if aligned is None or len(aligned) != count:
                return _distribute_fallback(count, f0, f1, min_start_sec)
            fixed: list[tuple[float, float, float]] = []
            cursor_sec = min_start_sec
            for st, en, conf in aligned:
                st_f = max(cursor_sec, st)
                en_f = max(st_f + 0.02, en)
                fixed.append((round(st_f, 3), round(en_f, 3), round(conf, 3)))
                cursor_sec = en_f
            return fixed

        # Subdivide pelo peso de caracteres próximo do ponto médio
        weights = [max(1, len(w)) for w in sub_words]
        total_w = sum(weights)
        acc = 0
        split_offset = 1
        for idx, wt in enumerate(weights[:-1], start=1):
            acc += wt
            if acc * 2 >= total_w:
                split_offset = idx
                break
        w_mid = w0 + split_offset
        left_weight = sum(weights[:split_offset])
        char_ratio = float(left_weight) / float(max(1, total_w))

        min_right_frames = max(2, w1 - w_mid)
        min_left_frames = max(2, w_mid - w0)
        est_mid_frame = f0 + int(round(sub_frames * char_ratio))
        margin = max(25, int(sub_frames * 0.15))
        left_f1 = max(f0 + min_left_frames, min(f1 - min_right_frames, est_mid_frame + margin))

        left_aligned = _align_range(w0, w_mid, f0, left_f1, min_start_sec)
        left_last_end = left_aligned[-1][1] if left_aligned else min_start_sec
        next_f0 = max(
            f0 + 1,
            min(f1 - min_right_frames, int((left_last_end - offset_seconds) / sec_per_frame)),
        )
        right_aligned = _align_range(w_mid, w1, next_f0, f1, left_last_end)
        return left_aligned + right_aligned

    # 1. Particionamento por âncoras lexicais CTC
    hyp_words = _decode_greedy_ctc_words(emissions, vocab, blank_id, word_delimiter_id)
    ref_norm = [_strip_accents_if_needed(w, vocab).replace("|", "") for w in words_text]
    hyp_norm = [h[0] for h in hyp_words]

    anchors: list[tuple[int, int]] = [(0, 0)]
    if hyp_norm:
        matcher = difflib.SequenceMatcher(None, ref_norm, hyp_norm, autojunk=False)
        for block in matcher.get_matching_blocks():
            if block.size == 0:
                continue
            if block.size >= 2 or (block.size == 1 and len(ref_norm[block.a]) >= 3):
                w_idx = block.a
                f_idx = hyp_words[block.b][1]
                prev_w, prev_f = anchors[-1]
                if w_idx > prev_w and f_idx - prev_f >= max(2, (w_idx - prev_w) * 2):
                    if len(words_text) - w_idx >= 1 and num_frames - f_idx >= max(2, len(words_text) - w_idx):
                        anchors.append((w_idx, f_idx))
    anchors.append((len(words_text), num_frames))

    results: list[tuple[float, float, float]] = []
    cursor_sec = offset_seconds
    for (w0, f0), (w1, f1) in zip(anchors, anchors[1:]):
        chunk_res = _align_range(w0, w1, f0, f1, cursor_sec)
        results.extend(chunk_res)
        if chunk_res:
            cursor_sec = chunk_res[-1][1]
    return results if len(results) == len(words_text) else None


def _load_ctc_pipeline(language: str, cache_dir: str, allow_download: bool) -> tuple[Any, Any, dict[str, int], int, int | None, str]:
    from transformers import AutoModelForCTC, AutoProcessor

    repo = _pick_ctc_repo(language)
    with contextlib.redirect_stdout(sys.stderr):
        processor = AutoProcessor.from_pretrained(
            repo,
            cache_dir=cache_dir,
            local_files_only=not allow_download,
        )
        model = AutoModelForCTC.from_pretrained(
            repo,
            cache_dir=cache_dir,
            local_files_only=not allow_download,
        )

    tokenizer = processor.tokenizer
    vocab = tokenizer.get_vocab()
    blank_id = tokenizer.pad_token_id if tokenizer.pad_token_id is not None else 0
    delimiter = getattr(tokenizer, "word_delimiter_token", "|") or "|"
    delimiter_id = vocab.get(delimiter)
    return processor, model, vocab, int(blank_id), delimiter_id, repo


def _sanitize_lines(lines: list[dict[str, Any]], duration: float) -> list[dict[str, Any]]:
    sanitized: list[dict[str, Any]] = []
    prev_end = 0.0
    for line in lines:
        words = line.get("words") or []
        clean_words: list[dict[str, Any]] = []
        for w in words:
            text = str(w.get("text", "")).strip()
            if not text:
                continue
            start = max(prev_end, float(w.get("start", prev_end)))
            start = min(duration, start)
            end = max(start, float(w.get("end", start)))
            end = min(duration, end)
            entry: dict[str, Any] = {
                "text": text,
                "start": round(start, 3),
                "end": round(end, 3),
            }
            if w.get("confidence") is not None:
                entry["confidence"] = round(float(w["confidence"]), 3)
            if w.get("syllables"):
                clean_syllables: list[dict[str, Any]] = []
                prev_syl = entry["start"]
                syllables_valid = True
                for s in w["syllables"]:
                    s_start = max(prev_syl, entry["start"], float(s.get("start", prev_syl)))
                    s_end = min(entry["end"], float(s.get("end", s_start)))
                    if s_end <= s_start:
                        syllables_valid = False
                        break
                    clean_s = dict(s)
                    clean_s["start"] = round(s_start, 6)
                    clean_s["end"] = round(s_end, 6)
                    if clean_s["end"] <= clean_s["start"]:
                        syllables_valid = False
                        break
                    clean_syllables.append(clean_s)
                    prev_syl = clean_s["end"]
                if syllables_valid and clean_syllables:
                    entry["syllables"] = clean_syllables
            if w.get("join_with_previous"):
                entry["join_with_previous"] = True
            clean_words.append(entry)
            prev_end = end

        if not clean_words:
            continue

        line_start = clean_words[0]["start"]
        line_end = clean_words[-1]["end"]
        line_text = " ".join(w["text"] for w in clean_words)
        sanitized.append({
            "start": line_start,
            "end": line_end,
            "text": line_text,
            "words": clean_words,
        })
    return sanitized


def run_transcribe(
    input_path: str,
    model_name: str,
    language: str,
    cache_dir: str,
    use_ctc_align: bool,
    allow_download: bool,
) -> dict[str, Any]:
    started = time.perf_counter()
    audio, duration = _decode_audio(input_path)
    repo_id = WHISPER_REPOS[model_name]
    warnings: list[str] = []

    from faster_whisper import WhisperModel

    with contextlib.redirect_stdout(sys.stderr):
        whisper = WhisperModel(
            repo_id,
            device="cpu",
            compute_type="int8",
            download_root=cache_dir,
            local_files_only=not allow_download,
        )
        lang_arg = None if _normalize_language(language) == "auto" else _normalize_language(language)
        segments_iter, info = whisper.transcribe(
            audio,
            language=lang_arg,
            word_timestamps=True,
            condition_on_previous_text=False,
            vad_filter=False,
            beam_size=5,
        )
        segments = list(segments_iter)

    detected_lang = _normalize_language(getattr(info, "language", None) or language)
    if detected_lang == "auto":
        detected_lang = "en"

    raw_lines: list[dict[str, Any]] = []
    for seg in segments:
        seg_words = getattr(seg, "words", None) or []
        if seg_words:
            words_list = [
                {
                    "text": w.word.strip(),
                    "start": float(w.start),
                    "end": float(w.end),
                    "confidence": float(getattr(w, "probability", 0.0)),
                }
                for w in seg_words
                if w.word and w.word.strip()
            ]
        else:
            tokens = [tok for tok in seg.text.strip().split() if tok]
            if not tokens:
                continue
            seg_dur = max(0.05, float(seg.end) - float(seg.start))
            step = seg_dur / len(tokens)
            words_list = [
                {
                    "text": tok,
                    "start": float(seg.start) + i * step,
                    "end": float(seg.start) + (i + 1) * step,
                    "confidence": None,
                }
                for i, tok in enumerate(tokens)
            ]

        if words_list:
            raw_lines.append({
                "start": float(seg.start),
                "end": float(seg.end),
                "text": seg.text.strip(),
                "words": words_list,
            })

    alignment_engine = "faster-whisper"
    if use_ctc_align and raw_lines:
        try:
            processor, ctc_model, vocab, blank_id, delimiter_id, ctc_repo = _load_ctc_pipeline(
                detected_lang, cache_dir, allow_download
            )
            for line in raw_lines:
                win_start = max(0.0, float(line["start"]) - 0.5)
                win_end = min(duration, float(line["end"]) + 0.5)
                s_idx = int(win_start * SAMPLE_RATE)
                e_idx = int(win_end * SAMPLE_RATE)
                chunk = audio[s_idx:e_idx]
                emissions, chunk_dur = _compute_ctc_emissions(chunk, processor, ctc_model)
                words_text = [w["text"] for w in line["words"]]
                aligned = _align_words_in_emissions(
                    words_text, emissions, win_start, chunk_dur, vocab, blank_id, delimiter_id
                )
                if aligned is not None and len(aligned) == len(line["words"]):
                    for w, (st, en, conf) in zip(line["words"], aligned):
                        w["start"] = st
                        w["end"] = en
                        w["confidence"] = conf
            alignment_engine = f"wav2vec2-ctc ({ctc_repo})"
            try:
                skipped = _attach_syllables(raw_lines, audio, detected_lang, processor, ctc_model, vocab, blank_id)
                warnings.append("Sílabas sugeridas e alinhadas por CTC; revise a divisão cantada." + (f" {skipped} palavra(s) sem sílabas." if skipped else ""))
            except ImportError:
                warnings.append("Instale pyphen no ambiente de letras para reconhecer sílabas.")
        except Exception as exc:
            warnings.append(
                f"Alinhamento fino wav2vec2 indisponível ({exc}); mantidos os timestamps do faster-whisper."
            )

    clean_lines = _sanitize_lines(raw_lines, duration)
    return {
        "schema_version": SCHEMA_VERSION,
        "language": detected_lang,
        "model": model_name,
        "alignment_engine": alignment_engine,
        "duration_seconds": round(duration, 3),
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "lines": clean_lines,
        "warnings": warnings,
    }


def run_align_lyrics(
    input_path: str,
    lyrics_file: str,
    language: str,
    cache_dir: str,
    allow_download: bool,
) -> dict[str, Any]:
    started = time.perf_counter()
    lyrics_path = Path(lyrics_file)
    if not lyrics_path.is_file():
        raise FileNotFoundError(f"Arquivo de letra não encontrado no WSL: {lyrics_file}")

    raw_text = lyrics_path.read_text(encoding="utf-8-sig")
    raw_lines_text = [re.sub(r"\s+", " ", ln).strip() for ln in raw_text.splitlines()]
    non_empty_lines = [ln for ln in raw_lines_text if ln]
    if not non_empty_lines:
        raise ValueError("A letra informada está vazia.")

    audio, duration = _decode_audio(input_path)
    lang = _normalize_language(language)
    if lang == "auto":
        lang = "pt"

    processor, ctc_model, vocab, blank_id, delimiter_id, ctc_repo = _load_ctc_pipeline(
        lang, cache_dir, allow_download
    )
    emissions, total_dur = _compute_ctc_emissions(audio, processor, ctc_model)

    line_word_lists = [ln.split() for ln in non_empty_lines]
    flat_words = [w for words in line_word_lists for w in words]

    aligned = _align_words_chunked(
        flat_words, emissions, 0.0, total_dur, vocab, blank_id, delimiter_id
    )
    if aligned is None or len(aligned) != len(flat_words):
        raise RuntimeError(
            "Não foi possível alinhar a letra informada ao áudio de voz. Verifique o idioma e se o áudio contém voz."
        )

    lines_out: list[dict[str, Any]] = []
    cursor = 0
    for words in line_word_lists:
        line_words: list[dict[str, Any]] = []
        for w in words:
            st, en, conf = aligned[cursor]
            cursor += 1
            line_words.append({
                "text": w,
                "start": st,
                "end": en,
                "confidence": conf,
            })
        lines_out.append({
            "start": line_words[0]["start"],
            "end": line_words[-1]["end"],
            "text": " ".join(words),
            "words": line_words,
        })

    syllable_warnings = ["Sílabas sugeridas por dicionário e alinhadas por CTC; revise a divisão cantada."]
    try:
        skipped = _attach_syllables(lines_out, audio, lang, processor, ctc_model, vocab, blank_id)
        if skipped:
            syllable_warnings.append(f"{skipped} palavra(s) sem alinhamento silábico confiável.")
    except ImportError:
        syllable_warnings = ["Instale pyphen no ambiente de letras para reconhecer sílabas; palavras alinhadas normalmente."]
    clean_lines = _sanitize_lines(lines_out, duration)
    return {
        "schema_version": SCHEMA_VERSION,
        "language": lang,
        "model": "manual-lyrics",
        "alignment_engine": f"wav2vec2-ctc ({ctc_repo})",
        "duration_seconds": round(duration, 3),
        "latency_ms": round((time.perf_counter() - started) * 1000.0, 2),
        "lines": clean_lines,
        "warnings": syllable_warnings,
    }



def _syllables_in_word(word, emissions, offset, duration, vocab, blank_id, language):
    """CTC character timing; dictionary boundaries are suggestions, never equal-time splits."""
    import pyphen
    dictionaries = {"pt": "pt_BR", "en": "en_US", "es": "es_ES"}
    if language not in dictionaries:
        return None
    text = word["text"]
    indexed = []
    for i, char in enumerate(text):
        normalized = _strip_accents_if_needed(char, vocab)
        for token in normalized:
            if token in vocab and token != "|" and token.isalpha():
                indexed.append((i, vocab[token]))
    if not indexed or duration <= 0 or len(emissions) < 2:
        return None
    spans = _viterbi_ctc_align(emissions, [token for _, token in indexed], blank_id)
    if spans is None:
        return None
    # Hyphenation is a linguistic proposal; CTC supplies the audio boundaries.
    cuts = [0] + list(pyphen.Pyphen(lang=dictionaries[language]).positions(text)) + [len(text)]
    frame_seconds = duration / len(emissions)
    result = []
    for a, b in zip(cuts, cuts[1:]):
        chosen = [spans[j] for j, (character, _) in enumerate(indexed) if a <= character < b]
        if not chosen:
            return None
        start = max(float(word["start"]), offset + chosen[0][0] * frame_seconds)
        end = min(float(word["end"]), offset + chosen[-1][1] * frame_seconds)
        if end <= start:
            return None
        start, end = round(start, 6), round(end, 6)
        if end <= start:
            return None
        # .NET character ranges use UTF-16 code units, not Python code points.
        result.append({"text": text[a:b], "start": start, "end": end,
                       "character_start": len(text[:a].encode("utf-16-le")) // 2,
                       "character_length": len(text[a:b].encode("utf-16-le")) // 2,
                       "confidence": round(sum(c[2] for c in chosen) / len(chosen), 3)})
    return result


def _attach_syllables(lines, audio, language, processor, model, vocab, blank_id):
    import pyphen
    skipped = 0
    for line in lines:
        words = line.get("words", [])
        if not words:
            continue
        start = max(0.0, float(words[0]["start"]) - 0.08)
        end = min(len(audio) / SAMPLE_RATE, float(words[-1]["end"]) + 0.08)
        chunk = audio[int(start*SAMPLE_RATE):int(end*SAMPLE_RATE)]
        if len(chunk) < 320:
            skipped += len(words)
            continue
        emissions, chunk_duration = _compute_ctc_emissions(chunk, processor, model)
        scale = len(emissions) / chunk_duration
        for word in words:
            word.pop("syllables", None)
            a = max(0, int((word["start"]-start)*scale))
            b = min(len(emissions), math.ceil((word["end"]-start)*scale))
            value = _syllables_in_word(word, emissions[a:b], start+a/scale, (b-a)/scale, vocab, blank_id, language)
            if value:
                word["syllables"] = value
            else:
                skipped += 1
    return skipped


def run_syllables(input_path, lyrics_file, language, cache_dir, allow_download):
    started = time.perf_counter()
    doc = json.loads(Path(lyrics_file).read_text(encoding="utf-8-sig"))
    audio, duration = _decode_audio(input_path)
    language = _normalize_language(doc.get("language") if language == "auto" else language)
    if language not in {"pt", "en", "es"}:
        raise ValueError("Escolha português, inglês ou espanhol para alinhar sílabas.")
    processor, model, vocab, blank_id, _, repo = _load_ctc_pipeline(language, cache_dir, allow_download)
    skipped = _attach_syllables(doc["lines"], audio, language, processor, model, vocab, blank_id)
    doc["warnings"] = list(doc.get("warnings", [])) + ["Sílabas sugeridas por dicionário e alinhadas por CTC ao áudio; revise a divisão cantada."]
    if skipped:
        doc["warnings"].append(f"{skipped} palavra(s) sem alinhamento silábico confiável; tempos originais mantidos.")
    doc["alignment_engine"] = f"{doc.get('alignment_engine', '')}; syllables: wav2vec2-ctc ({repo}) + pyphen"
    doc["latency_ms"] = round((time.perf_counter()-started)*1000, 2)
    return doc


def main() -> int:
    args = parse_args()
    cache_dir = Path(args.cache_dir)
    cache_dir.mkdir(parents=True, exist_ok=True)
    os.environ["HF_HOME"] = str(cache_dir)

    if args.mode == "health":
        print(json.dumps(check_health(cache_dir), ensure_ascii=False))
        return 0

    if not args.input:
        raise ValueError("--input é obrigatório para os modos transcribe e align.")

    if args.mode == "transcribe":
        result = run_transcribe(
            args.input,
            args.model,
            args.language,
            str(cache_dir),
            not args.no_ctc_align,
            args.allow_download,
        )
    elif args.mode == "syllables":
        if not args.lyrics_file:
            raise ValueError("Informe o JSON da letra em --lyrics-file.")
        result = run_syllables(args.input, args.lyrics_file, args.language, str(cache_dir), args.allow_download)
    else:
        if not args.lyrics_file:
            raise ValueError("--lyrics-file é obrigatório no modo align.")
        result = run_align_lyrics(
            args.input,
            args.lyrics_file,
            args.language,
            str(cache_dir),
            args.allow_download,
        )

    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        print(f"Erro no worker de letras: {exc}", file=sys.stderr)
        raise SystemExit(1)

