from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from contracts import DEFAULT_PROFILE, load_profile, read_json
from curation import write_json
from dataset_builder import dataset_id, split_summary
import voice_benchmark as benchmark


class VoiceBenchmarkTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.dataset = self.root / "dataset"
        self.dataset.mkdir()
        self.profile = load_profile(DEFAULT_PROFILE)

    def save(self, state, records):
        manifest = {"tipo": "dataset-voz", "versao_contrato": 2, "status": state,
                    "records": records, "particoes": split_summary(records)}
        manifest["versao_dataset"] = dataset_id(manifest)
        write_json(self.dataset / "manifest.json", manifest)
        return manifest

    def test_no_approved_or_too_few_origins_never_start_model_runtime(self):
        for state in ("sem_aprovados", "origens_insuficientes"):
            with self.subTest(state=state):
                manifest = self.save(state, [])
                output = self.root / state
                output.mkdir()
                with patch("training.train") as train, patch.object(benchmark, "render_audio") as render:
                    result = benchmark.run(SimpleNamespace(dataset=self.dataset), output, self.profile, {})
                    train.assert_not_called()
                    render.assert_not_called()
                self.assertEqual(result["motivo"], state)
                self.assertEqual(result["dataset"], manifest["versao_dataset"])
                self.assertFalse(result["treino_executado"])
                self.assertEqual(result["trechos_testados"], 0)
                self.assertEqual(list(output.iterdir()), [output / "benchmark.json"])

    def test_blocked_manifest_cannot_contain_records_or_fake_digest(self):
        self.save("sem_aprovados", [{"split": "test", "source": "a", "duracao_segundos": 1}])
        with self.assertRaisesRegex(ValueError, "partições devem permanecer vazias"):
            benchmark.dataset_manifest(self.dataset)
        manifest = self.save("sem_aprovados", [])
        manifest["versao_dataset"] = "corrompido"
        write_json(self.dataset / "manifest.json", manifest)
        with self.assertRaisesRegex(ValueError, "manifesto versionado"):
            benchmark.dataset_manifest(self.dataset)

    def test_paired_metrics_use_weighted_errors_not_mean_of_utterance_wer(self):
        test = [{"file": "a.wav", "source": "s1", "text": "Já."},
                {"file": "b.wav", "source": "s2", "text": "Uma frase de teste."}]
        voices = ("v1", "v2", "candidato")
        paths = {f"{name}/{row['file']}": row["file"] for name in voices for row in test}
        observations = {key: {"rtf": 0.5} for key in paths}
        words = {key: "Já." if key.endswith("a.wav") else "Uma frase de teste." for key in paths}
        words["v1/a.wav"] = ""
        records, totals = benchmark.evaluate(test, voices, paths, observations, words,
                                             {"v1_corpus": {"s1"}, "v2_treino": {"s2"}, "v2_validacao": set()})
        self.assertEqual(totals["v1"]["wer"], 1 / 5)
        self.assertEqual(totals["v1"]["erros_palavras"], 1)
        self.assertEqual(totals["v2"]["wer"], 0)
        self.assertEqual(totals["candidato"]["rtf_mediano"], 0.5)
        self.assertTrue(records[0]["exposicao_historica"]["v1_corpus"])
        self.assertTrue(records[1]["exposicao_historica"]["v2_treino"])
        self.assertEqual(set(records[0]["vozes"]), set(voices))

    def test_benchmark_baseline_verifies_frozen_model_and_worker(self):
        from contracts import sha256

        files = [*benchmark.REQUIRED_BASELINE]
        for name in benchmark.BASELINES.values():
            files.extend((f"modelos/{name}", f"modelos/{name}.json"))
        for name in files:
            path = self.root / name
            path.parent.mkdir(exist_ok=True, parents=True)
            path.write_bytes(name.encode())
        index = self.root / "SHA256SUMS"
        index.write_text("".join(f"{sha256(self.root / name)}  {name}\n" for name in files), encoding="utf-8")
        self.assertEqual(set(benchmark.baseline_snapshot(self.root)), set(files))
        (self.root / files[-1]).write_bytes(b"alterado")
        with self.assertRaisesRegex(ValueError, "baseline íntegra"):
            benchmark.baseline_snapshot(self.root)


if __name__ == "__main__":
    unittest.main()
