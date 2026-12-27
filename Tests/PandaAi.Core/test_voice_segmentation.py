from pathlib import Path
import sys
import unittest


try:
    import scipy
except ModuleNotFoundError:
    scipy = None

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
if scipy is not None:
    import numpy as np
    from contracts import DEFAULT_PROFILE, load_profile
    from segmentation import Word, segment


@unittest.skipUnless(scipy is not None, "A segmentação requer SciPy e NumPy.")
class SegmentationTests(unittest.TestCase):
    def setUp(self):
        self.rate = 1000
        self.settings = load_profile(DEFAULT_PROFILE)["segmentacao"]
        self.samples = np.full((8000, 1), 0.1, dtype=np.float32)
        self.samples[3300:4200] = 0
        self.regions = [(0.2, 3.3), (4.2, 7.9)]
        self.words = [Word(" Vamos", 0.2, 1), Word(" testar.", 1, 3.2),
                      Word(" Tudo", 4.3, 5.7), Word(" pronto!", 5.7, 7.8)]

    def run_plan(self, transcriptions):
        options = iter(transcriptions)
        return segment(self.samples, self.rate, self.words, self.regions, lambda clip: next(options), self.settings)

    def test_cut_preserves_padding_and_all_source_samples(self):
        spans, candidates, checks, reason = self.run_plan(["VAMOS testar!", "Tudo pronto."])
        self.assertIsNone(reason)
        self.assertEqual(len(spans), 2)
        self.assertEqual(candidates[0]["status"], "aceito")
        self.assertTrue(all(check["palavras_coincidem"] for check in checks))
        cut = spans[0][1]
        self.assertGreaterEqual(cut, 3400)
        self.assertLessEqual(cut, 4180)
        np.testing.assert_array_equal(np.concatenate([self.samples[start:end] for start, end in spans]), self.samples)

    def test_missing_inserted_or_shifted_word_rejects_cut(self):
        for decoded in (["Vamos.", "Tudo pronto."], ["Vamos já testar.", "Tudo pronto."],
                        ["Vamos.", "testar Tudo pronto."]):
            with self.subTest(decoded=decoded):
                spans, candidates, checks, reason = self.run_plan(decoded)
                self.assertEqual(spans, [(0, 8000)])
                self.assertEqual(reason, "retranscricao_divergente")
                self.assertEqual(candidates[0]["motivo"], "divergencia_na_retranscricao")
                self.assertFalse(checks[0]["palavras_coincidem"])

    def test_short_pause_and_continuous_speech_do_not_cut(self):
        for regions in ([(0, 8)], [(0, 3.95), (4.15, 8)], []):
            with self.subTest(regions=regions):
                self.regions = regions
                spans, candidates, checks, reason = self.run_plan([])
                self.assertEqual((spans, checks, reason), ([(0, 8000)], [], "sem_corte_seguro"))
                self.assertEqual(candidates[0]["motivo"], "sem_pausa_vad_com_padding")

    def test_breath_or_other_energy_in_vad_gap_prevents_cut(self):
        self.samples[3300:4200] = 0.04
        spans, candidates, _, _ = self.run_plan([])
        self.assertEqual(spans, [(0, 8000)])
        self.assertEqual(candidates[0]["motivo"], "pausa_com_energia")

    def test_invalid_overlapping_or_missing_word_timings_keep_whole_audio(self):
        for words in ([], [Word(" uma", 0, 4.4), Word(" palavra.", 4.3, 7)],
                      [Word(" fora.", 3.3, 9)]):
            with self.subTest(words=words):
                self.words = words
                self.assertEqual(self.run_plan([]), ([(0, 8000)], [], [], "temporizacao_asr_ausente_ou_invalida"))

    def test_preferred_max_is_not_a_forced_cut(self):
        self.samples = np.full((14000, 1), 0.005, dtype=np.float32)
        self.regions = [(0, 14)]
        self.words = [Word(" Uma", 0, 4), Word(" frase", 4, 8), Word(" longa.", 8, 14)]
        spans, _, _, _ = self.run_plan([])
        self.assertEqual(spans, [(0, 14000)])


if __name__ == "__main__":
    unittest.main()
