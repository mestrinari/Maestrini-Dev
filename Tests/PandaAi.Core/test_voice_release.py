from pathlib import Path
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from contracts import read_json, sha256
from curation import write_json
from dataset_builder import stable_hash
from voice_release import FILES, run


class VoiceReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        self.bench = root / "benchmark"
        self.bench.mkdir()
        self.install = root / "Brasil"
        self.install.mkdir()
        self.output = root / "execucao"
        self.output.mkdir()
        self.approval = root / "aprovacao.json"
        self.originals = []
        for name in ("pt_BR-panda-experimental.onnx", "pt_BR-panda-v2.onnx"):
            for suffix in ("", ".json"):
                path = self.install / (name + suffix)
                path.write_text(name + suffix, encoding="utf-8")
                self.originals.append((path, sha256(path)))

    def fixture(self, ready):
        benchmark = {"tipo": "benchmark-voz", "versao_contrato": 1, "status": "bloqueado",
                     "motivo": "sem_aprovados", "treino_executado": False}
        files = [FILES[0]]
        if ready:
            path = self.bench / FILES[2]
            path.parent.mkdir()
            path.write_bytes(b"conteudo sintetico de teste")
            config = self.bench / FILES[3]
            write_json(config, {"espeak": {"voice": "pt-br"}, "num_speakers": 1, "audio": {"sample_rate": 22050}})
            model = {"receita": {"dataset": "dataset-de-teste"}, "onnx_sha256": sha256(path),
                     "config_sha256": sha256(config)}
            model["versao_modelo"] = "panda-voz-" + stable_hash(model)
            write_json(self.bench / FILES[1], model)
            benchmark.update(status="concluido", treino_executado=True, trechos_testados=1, dataset="dataset-de-teste",
                             versao_modelo=model["versao_modelo"], trechos=[{"trecho": "teste.wav"}],
                             metricas={key: {"wer": 0.0, "cer": 0.0, "rtf_mediano": 0.5}
                                       for key in ("v1", "v2", "candidato")})
            files = FILES
        write_json(self.bench / "benchmark.json", benchmark)
        execution = {"tipo": "execucao-voz", "versao_contrato": 1, "etapa": "treinar-benchmark", "status": "concluida",
                     "artefatos": {name: sha256(self.bench / name) for name in files}}
        write_json(self.bench / "execucao.json", execution)
        if ready:
            self.make_approval(benchmark["versao_modelo"])
        return benchmark

    def make_approval(self, version, decision="aprovado"):
        write_json(self.approval, {"tipo": "aprovacao-modelo-voz", "versao_contrato": 1, "decisao": decision,
                                  "versao_modelo": version, "benchmark_sha256": sha256(self.bench / "benchmark.json"),
                                  "responsavel": "teste sintético", "justificativa": "verificação isolada"})

    def preserve_legacy(self):
        self.assertTrue(all(sha256(path) == expected for path, expected in self.originals))

    def test_no_approved_candidate_keeps_destination_untouched(self):
        self.fixture(False)
        self.assertEqual(run(self.bench, None, self.install, self.output)["motivo"], "sem_aprovados")
        self.assertFalse((self.install / "versoes").exists())
        self.preserve_legacy()

    def test_missing_and_negative_approval_block_ready_candidate(self):
        report = self.fixture(True)
        self.assertEqual(run(self.bench, None, self.install, self.output)["motivo"], "sem_aprovacao")
        self.make_approval(report["versao_modelo"], "rejeitado")
        self.assertEqual(run(self.bench, self.approval, self.install, self.output)["motivo"], "candidato_rejeitado")
        self.assertFalse((self.install / "versoes").exists())

    def test_wrong_approval_and_modified_model_do_not_publish(self):
        report = self.fixture(True)
        self.make_approval("panda-voz-" + "a" * 64)
        with self.assertRaisesRegex(ValueError, "aprovação vinculada"):
            run(self.bench, self.approval, self.install, self.output)
        self.make_approval(report["versao_modelo"])
        (self.bench / FILES[2]).write_bytes(b"modificado")
        with self.assertRaisesRegex(ValueError, "artefato íntegro"):
            run(self.bench, self.approval, self.install, self.output)
        self.assertFalse((self.install / "versoes").exists())

    def test_versioned_release_is_idempotent_and_preserves_legacy(self):
        benchmark = self.fixture(True)
        result = run(self.bench, self.approval, self.install, self.output)
        self.assertEqual(result["status"], "publicado")
        installed = self.install / "versoes" / result["id_app"]
        receipt = read_json(installed / "publicacao.json")
        self.assertEqual(receipt["modelVersion"], benchmark["versao_modelo"])
        self.assertEqual(receipt["status"], "aprovado")
        self.assertEqual(receipt["modelSha256"], sha256(installed / "voice.onnx"))
        self.assertEqual(run(self.bench, self.approval, self.install, self.output)["status"], "ja_publicado")
        (installed / "voice.onnx").write_bytes(b"mudou")
        with self.assertRaisesRegex(ValueError, "versão já ocupada"):
            run(self.bench, self.approval, self.install, self.output)
        self.preserve_legacy()


if __name__ == "__main__":
    unittest.main()
