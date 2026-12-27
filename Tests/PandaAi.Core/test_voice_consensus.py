from copy import deepcopy
import json
from pathlib import Path
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from consensus import compare, consensus, edit_counts, normalize
from contracts import sha256
from transcription import resume_records, verified_audio


class VoiceConsensusTests(unittest.TestCase):
    def test_normalization_is_deterministic_and_does_not_fold_contractions(self):
        text = "   Hoje são 21, com o PEN drive e quatorze casos.   "
        normalized = "hoje são vinte e um com o pendrive e catorze casos"
        self.assertEqual(normalize(text), normalized)
        self.assertEqual(normalize(normalized), normalized)
        self.assertNotEqual(normalize("para mim"), normalize("pra mim"))
        self.assertNotEqual(normalize("Item 007"), normalize("Item sete"))
        self.assertNotEqual(normalize("10,5"), normalize("dez cinco"))

    def test_stage_04_regression_cases(self):
        scenarios = {
            "panda_22_01": ("comeu o pendrive", "comeu pendrive", "omissao_lexical"),
            "panda_22_02": ("eu até dou nota dez", "eu até do nota 10", "substituicao_lexical"),
            "panda_23_02": ("por que o jurídico disse", "porque o jurídico disse", "grafia_contextual"),
            "panda_26_01": ("Ei respira fundo e olha para mim", "Eh respira fundo e olha pra mim", "interjeicao"),
            "panda_28_03": ("não há nada para resolver apenas estar presente", "não há nada para resolver",
                            "continuacao_divergente"),
            "panda_29_01": ("para todo mundo", "pra todo mundo", "contracao"),
        }
        for clip, (a, b, classification) in scenarios.items():
            with self.subTest(clip=clip):
                self.assertIn(classification, compare(a, b)["categorias"])
                result = consensus({"text": a, "segments": []}, {"text": b, "segments": []}, True, 0.6)
                self.assertEqual(result["status"], "revisao")
                self.assertIsNone(result["training_text"])

    def test_equivalent_spelling_numbers_and_case_are_distinguished_from_punctuation(self):
        result = compare("Olha, nota 10 e o pen drive.", "Olha, nota dez e o pendrive.")
        self.assertEqual(result["metricas"]["wer"], 0)
        self.assertEqual(result["categorias"], {"normalizacao_numerica": 1, "ortografia_equivalente": 1})
        self.assertEqual(compare("OLHA.", "Olha.")["categorias"], {"capitalizacao": 1})
        self.assertEqual(compare("Hoje.", "Hoje!")["categorias"], {"pontuacao": 1})
        self.assertEqual(compare("Olha, aqui hoje.", "Olha aqui, hoje.")["categorias"], {"pontuacao": 1})

    def test_wer_cer_mer_and_empty_reference(self):
        result = compare("um gato azul", "um pato bem azul")
        self.assertEqual(edit_counts("um gato azul".split(), "um pato bem azul".split()), (1, 0, 1))
        self.assertAlmostEqual(result["metricas"]["wer"], 2 / 3)
        self.assertAlmostEqual(result["metricas"]["cer"], 5 / 12)
        self.assertEqual(result["metricas"]["mer"], 0.5)
        empty = compare("", "exemplo inesperado")["metricas"]
        self.assertIsNone(empty["wer"])
        self.assertEqual(empty["insercoes"], 2)
        self.assertEqual(empty["mer"], 1.0)

    def test_training_text_requires_support_and_does_not_mutate_asr(self):
        a = {"text": "  Olha, nota 10. ", "segments": [{"no_speech_prob": 0.01}]}
        b = {"text": "Olha, nota dez.", "segments": [{"no_speech_prob": 0.05}]}
        raw = deepcopy((a, b))
        result = consensus(a, b, True, 0.6)
        self.assertEqual(result["training_text"], "Olha, nota dez.")
        self.assertEqual((a, b), raw)
        for status in (False, None):
            self.assertIsNone(consensus(a, b, status, 0.6)["training_text"])
        b["segments"][0]["no_speech_prob"] = 0.91
        weak = consensus(a, b, True, 0.6)
        self.assertIn("possivel_texto_sem_evidencia_acustica", weak["motivos_revisao"])
        self.assertIsNone(weak["training_text"])
        b["segments"][0]["no_speech_prob"] = None
        self.assertIsNotNone(consensus(a, b, True, 0.6)["training_text"])

    def test_audio_hash_must_match_both_incoming_contracts(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            wav = root / "wavs/clip.wav"
            wav.parent.mkdir()
            wav.write_bytes(b"pcm")
            relative = "wavs/clip.wav"
            correct = {relative: sha256(wav)}
            piece = {"arquivo": relative, "sha256": correct[relative]}
            self.assertEqual(verified_audio(root, piece, correct), wav)
            wav.write_bytes(b"modified")
            with self.assertRaises(ValueError):
                verified_audio(root, piece, correct)
            with self.assertRaises(ValueError):
                verified_audio(root, {**piece, "arquivo": "../clip.wav"}, correct)

    def test_resume_keeps_raw_results_and_rejects_different_inputs(self):
        with tempfile.TemporaryDirectory() as root:
            prior, output = (Path(root) / part for part in ("prior", "output"))
            prior.mkdir()
            output.mkdir()
            row = {"trecho": "wavs/clip.wav", "passe": "a", "text": " Olá", "segments": [{"text": " Olá"}]}
            journal = prior / "asr-bruto.jsonl"
            journal.write_text(json.dumps(row) + "\n", encoding="utf-8")
            profile = {"asr": {"vad_limiar": 0.35}}
            inputs = {"modelo_a": {"sha256": "origem"}}
            (prior / "execucao.json").write_text(json.dumps({"etapa": "transcrever", "status": "iniciada",
                "configuracao_efetiva": profile, "entradas": inputs}), encoding="utf-8")
            current = {"entradas": {**inputs, "retomada": {"asr-bruto.jsonl": {"sha256": sha256(journal)}}}}
            record = output / "execucao.json"
            record.write_text(json.dumps(current), encoding="utf-8")
            self.assertEqual(resume_records(prior, output, profile), {("wavs/clip.wav", "a"): row})
            self.assertEqual(json.loads(journal.read_text(encoding="utf-8")), row)
            current["entradas"]["modelo_a"]["sha256"] = "outro"
            record.write_text(json.dumps(current), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "retomada compatível"):
                resume_records(prior, output, profile)


if __name__ == "__main__":
    unittest.main()
