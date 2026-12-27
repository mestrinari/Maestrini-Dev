import sys
import unittest
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parents[2] / "Tools" / "MusicAudio"
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

try:
    import numpy as np
except ImportError:
    np = None  # type: ignore[assignment]

import transcribe_lyrics as tl


@unittest.skipIf(np is None, "numpy não instalado neste ambiente Python")
class TranscribeLyricsChunkedCtcTests(unittest.TestCase):
    def _build_vocab(self):
        chars = list("abcdefghijklmnopqrstuvwxyz|")
        vocab = {ch: idx + 1 for idx, ch in enumerate(chars)}
        return vocab, 0, vocab["|"]

    def test_align_words_chunked_respects_budget_with_anchors(self):
        vocab, blank_id, delim_id = self._build_vocab()
        words = ["quando", "noite", "chega", "devagar", "canta", "forte", "agora", "sempre"]
        num_frames = 320
        vocab_size = len(vocab) + 1
        emissions = np.full((num_frames, vocab_size), -6.0, dtype=np.float32)
        emissions[:, blank_id] = -0.5

        cursor = 4
        for idx, word in enumerate(words):
            for ch in word:
                emissions[cursor, vocab[ch]] = -0.05
                emissions[cursor, blank_id] = -5.0
                cursor += 3
            if idx < len(words) - 1:
                emissions[cursor, delim_id] = -0.05
                emissions[cursor, blank_id] = -5.0
                cursor += 4

        observed_bytes: list[int] = []
        orig_viterbi = tl._viterbi_ctc_align

        def spy_viterbi(em, tokens, blank):
            observed_bytes.append(int(em.shape[0]) * (2 * len(tokens) + 1) * 12)
            return orig_viterbi(em, tokens, blank)

        tl._viterbi_ctc_align = spy_viterbi
        try:
            aligned = tl._align_words_chunked(
                words,
                emissions,
                offset_seconds=0.0,
                window_duration=16.0,
                vocab=vocab,
                blank_id=blank_id,
                word_delimiter_id=delim_id,
                max_trellis_bytes=4096,
            )
        finally:
            tl._viterbi_ctc_align = orig_viterbi

        self.assertIsNotNone(aligned)
        self.assertEqual(len(aligned), len(words))
        self.assertTrue(all(b <= 4096 for b in observed_bytes), f"Orçamento excedido: {observed_bytes}")
        prev_end = 0.0
        for st, en, _ in aligned:
            self.assertGreaterEqual(st, prev_end - 1e-6)
            self.assertGreater(en, st)
            self.assertLessEqual(en, 16.0 + 1e-6)
            prev_end = en

    def test_align_words_chunked_uniform_emissions_fallback(self):
        vocab, blank_id, delim_id = self._build_vocab()
        words = ["sol", "lua", "mar", "ceu", "vento", "rio", "flor", "luz"]
        num_frames = 240
        vocab_size = len(vocab) + 1
        emissions = np.full((num_frames, vocab_size), -2.5, dtype=np.float32)

        aligned = tl._align_words_chunked(
            words,
            emissions,
            offset_seconds=1.0,
            window_duration=12.0,
            vocab=vocab,
            blank_id=blank_id,
            word_delimiter_id=delim_id,
            max_trellis_bytes=4096,
        )
        self.assertIsNotNone(aligned)
        self.assertEqual(len(aligned), len(words))
        prev_end = 1.0
        for st, en, _ in aligned:
            self.assertGreaterEqual(st, prev_end - 1e-6)
            self.assertGreater(en, st)
            self.assertLessEqual(en, 13.0 + 1e-6)
            prev_end = en


if __name__ == "__main__":
    unittest.main()

