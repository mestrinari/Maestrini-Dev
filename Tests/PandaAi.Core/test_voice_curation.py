from copy import deepcopy
import json
from pathlib import Path
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from curation import disposition, preview_text, read_review


class VoiceCurationTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.file = Path(directory.name) / "decisoes.json"
        self.clip = "wavs/teste.wav"
        self.original = {"status": "revisao", "sha256_wav": "hash-fixado", "texto_treino": None,
                         "motivos": [{"nivel": "revisao", "codigo": "emocao_incerta", "evidencia": []}]}
        self.row = {"trecho": self.clip, "sha256_wav": self.original["sha256_wav"], "acao": "corrigir",
                    "revisor": "Revisor sintético", "escuta_confirmada": True, "texto": "Uma fala.",
                    "notas": "Decisão sintética para teste.", "motivos_resolvidos": ["emocao_incerta"]}

    def read(self, rows, digest="gate"):
        self.file.write_text(json.dumps({"tipo": "decisoes-curadoria-voz", "versao_contrato": 1,
                             "quality_gate_sha256": digest, "decisoes": rows}), encoding="utf-8")
        return read_review(self.file, "gate", {self.clip: self.original})

    def test_read_reviewer_decision_binds_to_gate_and_wav(self):
        self.assertEqual(self.read([self.row]), {self.clip: self.row})
        self.assertEqual(self.read([]), {})
        for row, digest in ((self.row, "outro-gate"), ({**self.row, "sha256_wav": "outro-wav"}, "gate"),
                            ({**self.row, "trecho": "wavs/outro.wav"}, "gate")):
            with self.subTest(row=row, digest=digest), self.assertRaises(ValueError):
                self.read([row], digest)

    def test_requires_listening_attestation_and_nonempty_justification(self):
        for override in ({"escuta_confirmada": False}, {"notas": " "}, {"revisor": ""},
                         {"texto": "falso|campo"}, {"texto": "  "}, {"acao": []}):
            with self.subTest(override=override), self.assertRaises(ValueError):
                self.read([{**self.row, **override}])
        with self.assertRaises(ValueError):
            self.read([self.row, self.row])

    def test_refuses_clearance_of_objective_alignment_problem(self):
        self.original["motivos"].append({"nivel": "revisao", "codigo": "cobertura_lexical_baixa"})
        with self.assertRaisesRegex(ValueError, "motivos resolvidos"):
            self.read([{**self.row, "motivos_resolvidos": ["cobertura_lexical_baixa"]}])
        objective = {"nivel": "rejeicao", "codigo": "hash_audio_divergente"}
        result = disposition(self.original, self.row, {"motivos": [objective, *self.original["motivos"]]})
        self.assertEqual(result["status"], "rejeitado")
        self.assertIsNone(result["texto_treino"])
        self.assertIn(objective, result["motivos"])

    def test_reassessment_keeps_pending_clips_and_input_evidence(self):
        before = deepcopy(self.original)
        pending = disposition(self.original, None, self.original)
        self.assertEqual(pending["status"], "revisao")
        self.assertIsNone(pending["texto_treino"])
        cleared = disposition(self.original, self.row, self.original)
        self.assertEqual(cleared, {"status": "aprovado", "motivos": [], "texto_treino": "Uma fala."})
        self.assertEqual(self.original, before)

    def test_rejection_after_listening_is_recorded(self):
        row = {**self.row, "acao": "rejeitar", "texto": None, "motivos_resolvidos": []}
        decision = self.read([row])[self.clip]
        result = disposition(self.original, decision, self.original)
        self.assertEqual(result["status"], "rejeitado")
        self.assertEqual(result["motivos"][-1]["codigo"], "rejeicao_na_escuta")

    def test_proposals_do_not_mutate_raw_or_guess_contractions(self):
        raw = "  Tem 10 casos  no pen drive pra mim. "
        self.assertEqual(preview_text(raw), "Tem dez casos no pendrive pra mim.")
        self.assertEqual(raw, "  Tem 10 casos  no pen drive pra mim. ")


if __name__ == "__main__":
    unittest.main()
