import json
from pathlib import Path
import sys
import tempfile
import unittest


try:
    import scipy
except ModuleNotFoundError:
    scipy = None

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
if scipy is not None:
    import numpy as np
    from alignment import align_text, ctc_path, read_transcription
    from contracts import DEFAULT_PROFILE, load_profile, sha256


@unittest.skipUnless(scipy is not None, "O alinhamento requer SciPy e NumPy.")
class ForcedAlignmentTests(unittest.TestCase):
    def setUp(self):
        self.vocab = {character: i for i, character in enumerate("_|abcá")}
        self.settings = load_profile(DEFAULT_PROFILE)["alinhamento"]

    def emissions(self, characters):
        scores = np.full((len(characters), len(self.vocab)), 0.002)
        for index, character in enumerate(characters):
            scores[index, self.vocab[character]] = 1 - 0.002 * (len(self.vocab) - 1)
        return np.log(scores)

    def align(self, frames, text, duration=None):
        return align_text(self.emissions(frames), text, self.vocab, 0, 0.02, 0,
                          0.02 * len(frames) if duration is None else duration, self.settings)

    def test_fixed_path_respects_repeated_letters_and_word_boundaries(self):
        result = self.align("_a_a_|_cá__", "aa cá")
        self.assertEqual(result["status"], "alinhado")
        left, right = result["palavras"]
        self.assertEqual(left["inicio_segundos"], 0.02)
        self.assertEqual(left["fim_segundos"], 0.08)
        self.assertEqual(right["inicio_segundos"], 0.14)
        self.assertEqual(right["fim_segundos"], 0.18)
        self.assertLessEqual(left["fim_segundos"], right["inicio_segundos"])
        self.assertGreater(result["confidence"], 0.98)

    def test_impossible_path_requires_blank_for_repeat(self):
        self.assertIsNone(ctc_path(self.emissions("aa"), [2, 2], 0))
        result = self.align("aa", "aa")
        self.assertEqual(result["status"], "sem_alinhamento")
        self.assertEqual(result["palavras"][0]["motivo"], "caminho_ctc_impossivel")

    def test_long_target_indexes_more_than_127_states(self):
        letters = "ab" * 65
        path = ctc_path(self.emissions(letters), [self.vocab[c] for c in letters], 0)
        np.testing.assert_array_equal(path, np.arange(1, 2 * len(letters), 2))

    def test_missing_transcript_word_has_no_confirmed_bounds(self):
        result = self.align("_a__|____cá__", "a b cá")
        self.assertEqual(result["status"], "parcial")
        self.assertEqual(result["palavras_sem_alinhamento"], ["b"])
        word = result["palavras"][1]
        self.assertEqual(word["motivo"], "baixa_evidencia_ctc")
        self.assertIsNone(word["inicio_segundos"])
        self.assertIsNone(word["fim_segundos"])
        self.assertIsNotNone(word["intervalo_proposto_segundos"])

    def test_additional_audio_word_is_reported_with_a_valid_interval(self):
        result = self.align("_a__|__b__|__cá__", "a cá")
        self.assertEqual(result["status"], "parcial")
        extra, = result["ctc_sem_correspondencia"]
        self.assertEqual(extra["palavra_ctc"], "b")
        self.assertLess(extra["inicio_segundos"], extra["fim_segundos"])

    def test_invalid_tail_and_unsupported_char_are_flagged(self):
        result = self.align("_a____b", "a ł b", duration=0.125)
        self.assertEqual([row["motivo"] for row in result["palavras"]],
                         [None, "simbolo_fora_vocabulario", "limites_invalidos"])
        self.assertIn([0.04, 0.125], result["intervalos_sem_palavra_confirmada_segundos"])

    def test_transcription_reader_rejects_tampered_raw(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            report = root / "transcricao.json"
            journal = root / "asr-bruto.jsonl"
            report.write_text(json.dumps({"versao_contrato": 1, "tipo": "consenso-transcricao-voz"}), encoding="utf-8")
            journal.write_text('{"trecho":"a","passe":"a","text":"fala"}\n', encoding="utf-8")
            run = {"versao_contrato": 1, "tipo": "execucao-voz", "etapa": "transcrever", "status": "concluida",
                   "artefatos": {path.name: sha256(path) for path in (report, journal)}}
            (root / "execucao.json").write_text(json.dumps(run), encoding="utf-8")
            self.assertEqual(read_transcription(root)[2], {("a", "a"): "fala"})
            journal.write_text("{}", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "asr-bruto"):
                read_transcription(root)


if __name__ == "__main__":
    unittest.main()
