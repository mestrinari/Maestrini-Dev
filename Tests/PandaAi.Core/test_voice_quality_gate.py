import json
from pathlib import Path
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from contracts import DEFAULT_PROFILE, load_profile, sha256
from quality_gate import LINKS, STAGES, audio_error, decide, load_evidence


class QualityGateTests(unittest.TestCase):
    def setUp(self):
        self.config = load_profile(DEFAULT_PROFILE)["quality_gate"]
        self.inspection = {"status": "aprovado", "alertas": [], "bloqueios": []}
        self.transcript = {"status": "consenso_textual", "training_text": "Uma fala.",
                           "normalized_text": {"referencia": "uma fala", "hipotese": "uma fala"}, "motivos_revisao": []}
        self.alignment = {"status": "alinhado", "confidence": 0.84, "palavras_sem_alinhamento": [],
                          "ctc_sem_correspondencia": [],
                          "palavras": [{"status": "alinhado", "inicio_segundos": 0.1, "fim_segundos": 0.8},
                                       {"status": "alinhado", "inicio_segundos": 1, "fim_segundos": 1.7}]}
        self.prosody = {"alertas": [], "identidade": {"similaridade_cosseno": 0.8}}
        self.emotion = {"status": "sugestao_consistente", "motivos_revisao": []}

    def decision(self, integrity=None, rare=()):
        return decide(self.config, 2.0, integrity, self.inspection, self.transcript, self.alignment,
                      self.prosody, self.emotion, list(rare))

    def test_approve_only_with_clear_evidence_and_exportable_text(self):
        result = self.decision(rare=["ʎ"])
        self.assertEqual(result["status"], "aprovado")
        self.assertEqual(result["texto_treino"], "Uma fala.")
        self.config["revisar_fonemas_pouco_representados"] = True
        report = self.decision(rare=["ʎ"])
        self.assertEqual(report["status"], "revisao")
        self.assertEqual(report["motivos"][0]["evidencia"], ["ʎ"])
        self.assertIsNone(report["texto_treino"])

    def test_emotional_flag_can_be_configured_without_approving_bad_transcription(self):
        self.emotion.update(status="revisao", motivos_revisao=["classes_proximas"])
        self.assertEqual(self.decision()["status"], "revisao")
        self.config["revisar_emocao_incerta"] = False
        self.assertEqual(self.decision()["status"], "aprovado")
        self.transcript.update(status="revisao", motivos_revisao=["omissao_lexical"])
        result = self.decision()
        self.assertEqual(result["status"], "revisao")
        self.assertEqual(result["motivos"][0]["codigo"], "transcricao_pendente")
        self.assertIsNone(result["texto_treino"])

    def test_overlap_and_hash_error_override_review_and_keep_all_reasons(self):
        self.alignment["palavras"][1]["inicio_segundos"] = 0.7
        self.emotion.update(status="revisao", motivos_revisao=["classes_proximas"])
        result = self.decision("hash_audio_divergente")
        self.assertEqual(result["status"], "rejeitado")
        self.assertIsNone(result["texto_treino"])
        self.assertCountEqual([row["codigo"] for row in result["motivos"]],
                              ["hash_audio_divergente", "limites_de_palavra_invalidos", "emocao_incerta"])

    def test_alignment_has_distinct_rejection_and_review_thresholds(self):
        self.alignment["palavras"][1] = {"status": "sem_alinhamento", "inicio_segundos": None, "fim_segundos": None}
        self.assertEqual(self.decision()["status"], "revisao")
        self.config["cobertura_alinhamento_rejeicao"] = 0.6
        report = self.decision()
        self.assertEqual(report["cobertura_alinhamento"], 0.5)
        self.assertEqual(report["status"], "rejeitado")

    def test_no_speech_and_blocked_original_are_rejections(self):
        self.transcript["normalized_text"] = {"referencia": "", "hipotese": ""}
        self.inspection.update(status="bloqueado", bloqueios=["duracao_incompativel"])
        result = self.decision()
        self.assertEqual(result["status"], "rejeitado")
        self.assertCountEqual([row["codigo"] for row in result["motivos"]],
                              ["origem_bloqueada_na_inspecao", "transcricao_sem_texto"])

    def test_wav_hash_is_checked_and_path_traversal_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            relative = "wavs/amostra.wav"
            path = root / relative
            path.parent.mkdir()
            path.write_bytes(b"audio")
            expected = sha256(path)
            self.assertIsNone(audio_error(root, relative, expected, expected))
            self.assertEqual(audio_error(root, "../amostra.wav", expected, expected), "caminho_audio_invalido")
            path.write_bytes(b"outro")
            self.assertEqual(audio_error(root, relative, expected, expected), "hash_audio_divergente")
            path.unlink()
            self.assertEqual(audio_error(root, relative, expected, expected), "audio_ausente")

    def test_reports_from_incompatible_runs_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            folders, runs, digests = {}, {}, {}
            for key, (stage, name, kind) in STAGES.items():
                folder = Path(directory) / key
                folder.mkdir()
                report = folder / name
                report.write_text(json.dumps({"versao_contrato": 1, "tipo": kind}), encoding="utf-8")
                folders[key], digests[key] = folder, sha256(report)
                runs[key] = {"versao_contrato": 1, "tipo": "execucao-voz", "etapa": stage, "status": "concluida",
                             "artefatos": {name: digests[key]}, "entradas": {}}
            for derived, parent, keys in LINKS:
                branch = runs[derived]["entradas"]
                for key in keys:
                    branch = branch.setdefault(key, {})
                branch["sha256"] = digests[parent]
            for key, run in runs.items():
                (folders[key] / "execucao.json").write_text(json.dumps(run), encoding="utf-8")
            self.assertEqual(set(load_evidence(folders)[0]), set(STAGES))
            runs["emocao"]["entradas"]["prosodia"]["sha256"] = "outra-execucao"
            (folders["emocao"] / "execucao.json").write_text(json.dumps(runs["emocao"]), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "emoção|emocao"):
                load_evidence(folders)


if __name__ == "__main__":
    unittest.main()
