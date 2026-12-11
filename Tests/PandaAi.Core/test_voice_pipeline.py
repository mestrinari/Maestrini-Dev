import copy
import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
import contracts
import pipeline


class VoiceContractsTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.profile = self.root / "perfil.json"
        self.default = contracts.read_json(contracts.DEFAULT_PROFILE)

    def save(self, data):
        self.profile.write_text(json.dumps(data), encoding="utf-8")

    def args(self):
        return ["preparar", "--perfil", str(self.profile), "--origem", str(self.root),
                "--modelo-asr", str(self.root / "asr"), "--saida", str(self.root / "runs")]

    def latest(self):
        record, = (self.root / "runs").glob("*/execucao.json")
        return record, contracts.read_json(record)

    def test_validate_config_contract_and_bounds(self):
        self.assertEqual(contracts.load_profile(contracts.DEFAULT_PROFILE), self.default)
        for section, field, invalid in (
            ("asr", "vad_limiar", 1.1), ("asr", "threads", True), ("audio", "passo_busca_ms", 600),
            ("treino", "voz", "../sobrescrita"), ("exportacao", "motor", "outro"),
            ("curadoria", "origens_validacao", [999]),
        ):
            with self.subTest(section=section, field=field):
                config = copy.deepcopy(self.default)
                config[section][field] = invalid
                self.save(config)
                with self.assertRaises(ValueError):
                    contracts.load_profile(self.profile)

    def test_rejects_missing_duplicate_and_future_fields(self):
        for data in ('{"versao_contrato":1,"versao_contrato":2}', "{}", json.dumps({**self.default, "extra": 1}),
                     json.dumps({**self.default, "versao_contrato": 2})):
            with self.subTest(data=data[:60]):
                self.profile.write_text(data, encoding="utf-8")
                with self.assertRaises(ValueError):
                    contracts.load_profile(self.profile)

    def test_stage_01_profile_receives_effective_inspection_defaults(self):
        saved = copy.deepcopy(self.default)
        del saved["inspecao"]
        self.save(saved)
        effective = contracts.load_profile(self.profile)
        self.assertEqual(effective["inspecao"], self.default["inspecao"])
        self.assertNotIn("inspecao", contracts.read_json(self.profile))
        effective["inspecao"]["dropout_maximo_ms"] = 10
        self.save(effective)
        with self.assertRaisesRegex(ValueError, "inspecao.dropout"):
            contracts.load_profile(self.profile)

    def test_invalid_configuration_is_logged_before_loading_any_engine(self):
        self.save({})
        with contextlib.redirect_stdout(io.StringIO()), patch.object(pipeline, "run_stage") as stage:
            with self.assertRaises(ValueError):
                pipeline.main(self.args())
            stage.assert_not_called()
        _, record = self.latest()
        self.assertEqual(record["status"], "falhou")
        self.assertIsNone(record["configuracao_efetiva"])
        self.assertIn("fim_utc", record)

    def test_successful_execution_records_actual_profile_and_artifacts(self):
        self.default["asr"]["threads"] = 2
        self.save(self.default)
        (self.root / "manifest.json").write_text("{}", encoding="utf-8")
        snapshot = self.root / "asr"
        snapshot.mkdir()
        (snapshot / "model.bin").write_bytes(b"checkpoint")

        def run(stage_args, folder, profile):
            during = contracts.read_json(folder / "execucao.json")
            self.assertEqual(during["status"], "iniciada")
            self.assertEqual(profile["asr"]["threads"], 2)
            (folder / "resultado.txt").write_text("ok", encoding="utf-8")
            return {"ok": True}

        with contextlib.redirect_stdout(io.StringIO()), patch.object(pipeline, "run_stage", run):
            pipeline.main(self.args())
        path, record = self.latest()
        self.assertEqual(record["status"], "concluida")
        self.assertEqual(record["versao_contrato"], 1)
        self.assertEqual(record["configuracao_efetiva"], self.default)
        self.assertEqual(record["artefatos"]["resultado.txt"], contracts.sha256(path.parent / "resultado.txt"))
        self.assertEqual(record["entradas"]["modelo_asr"]["model.bin"]["sha256"],
                         contracts.sha256(snapshot / "model.bin"))

    def test_dataset_rejects_modified_audio_and_source_leakage(self):
        wavs = self.root / "wavs"
        wavs.mkdir()
        rows = []
        for index, split in enumerate(("train", "validation"), 1):
            clip = wavs / f"panda_{index:02d}_01.wav"
            clip.write_bytes(bytes([index]))
            rows.append({"file": clip.name, "split": split, "source": index,
                         "text": "Olá.", "sha256": contracts.sha256(clip)})
        manifest = {"versao_contrato": 1, "tipo": "dataset-voz", "records": rows}
        path = self.root / "manifest.json"
        path.write_text(json.dumps(manifest), encoding="utf-8")
        self.assertEqual(contracts.read_dataset(self.root), manifest)
        rows[1]["source"] = 1
        path.write_text(json.dumps(manifest), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "gravação"):
            contracts.read_dataset(self.root)
        rows[1]["source"] = 2
        path.write_text(json.dumps(manifest), encoding="utf-8")
        clip.write_bytes(b"alterado")
        with self.assertRaisesRegex(ValueError, clip.name):
            contracts.read_dataset(self.root)

    def test_export_requires_a_successful_versioned_training_with_intact_outputs(self):
        training = self.root / "treino"
        training.mkdir()
        for name in ("best.ckpt", "voice.onnx.json"):
            (training / name).write_bytes(name.encode("utf-8"))
        record_path = self.root / "execucao.json"
        record = {"versao_contrato": 1, "tipo": "execucao-voz", "etapa": "treinar",
                  "status": "concluida", "artefatos": {
                      f"treino/{file.name}": contracts.sha256(file) for file in training.iterdir()}}
        record_path.write_text(json.dumps(record), encoding="utf-8")
        args = SimpleNamespace(etapa="exportar", treino=self.root)
        self.assertIn("treino/best.ckpt", pipeline.inputs(args))
        (training / "best.ckpt").write_bytes(b"alterado")
        with self.assertRaisesRegex(ValueError, "artefatos"):
            pipeline.inputs(args)
        record["versao_contrato"] = 2
        record_path.write_text(json.dumps(record), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "execução de treino"):
            pipeline.inputs(args)


if __name__ == "__main__":
    unittest.main()
