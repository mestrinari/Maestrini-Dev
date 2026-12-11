import contextlib
from dataclasses import dataclass
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch


WORKER = Path(__file__).resolve().parents[2] / "Tools" / "Asr" / "asr.py"
SPEC = importlib.util.spec_from_file_location("panda_asr", WORKER)
asr = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(asr)
DEFAULT = WORKER.with_name("default-profile.json")


@dataclass
class DecodingOptions:
    beam_size: int
    temperatures: list


@dataclass
class VadOptions:
    threshold: float
    max_speech_duration_s: float = float("inf")


class AsrChecks(unittest.TestCase):
    def run_cli(self, args):
        output = io.StringIO()
        with patch.object(sys, "argv", [str(WORKER), *args]), contextlib.redirect_stdout(output):
            return asr.main(), json.loads(output.getvalue())

    def test_benchmark_and_app_apply_same_snapshot_and_record_observations(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            snapshot = root / "snapshots" / "revision-test"
            snapshot.mkdir(parents=True)
            (snapshot / "model.bin").write_bytes(b"weights")
            (snapshot / "tokenizer.json").write_text("{}", encoding="utf-8")
            wav = root / "input.wav"
            wav.write_bytes(b"audio")
            reference = root / "reference.txt"
            reference.write_text("FALA sintetica.", encoding="utf-8")
            profile = json.loads(DEFAULT.read_bytes())
            profile["fasterWhisper"].update(beamSize=2, vadThreshold=0.35, temperatures=[0], randomSeed=7)
            profile_path = root / "profile.json"
            profile_path.write_text(json.dumps(profile), encoding="utf-8")
            configured = []
            seeds = []

            class FakeWhisper:
                def __init__(self, path, **kwargs):
                    self.model = SimpleNamespace(device="cpu", compute_type="int8_float32")
                    configured.append((path, kwargs))

                def transcribe(self, audio, **kwargs):
                    self_test.assertEqual(audio.read(), b"audio")
                    configured.append(kwargs)
                    return iter([SimpleNamespace(text="fala sintetica")]), SimpleNamespace(
                        language="pt", duration=1.1,
                        transcription_options=DecodingOptions(kwargs["beam_size"], kwargs["temperature"]),
                        vad_options=VadOptions(kwargs["vad_parameters"]["threshold"]),
                    )

            self_test = self
            modules = {
                "ctranslate2": SimpleNamespace(__version__="ct2-test", set_random_seed=seeds.append),
                "faster_whisper": SimpleNamespace(__version__="fw-test", WhisperModel=FakeWhisper,
                                                  download_model=lambda *args, **kwargs: str(snapshot)),
                "huggingface_hub.utils": SimpleNamespace(LocalEntryNotFoundError=FileNotFoundError),
            }
            runs = root / "runs"
            base = ["--wav", str(wav), "--runs-dir", str(runs)]
            worker_hash = hashlib.sha256(WORKER.read_bytes()).hexdigest()
            with patch.dict(sys.modules, modules), patch.dict(asr.os.environ):
                app_code, app = self.run_cli(base + ["--profile-json", json.dumps(profile), "--worker-sha256", worker_hash])
                bench_code, benchmark = self.run_cli(base + ["--profile", str(profile_path), "--reference", str(reference)])
            self.assertEqual((app_code, bench_code), (0, 0))
            self.assertEqual(configured[:2], configured[2:])
            self.assertEqual(seeds, [7, 7])
            self.assertEqual(configured[1]["beam_size"], 2)
            self.assertEqual(app["effectiveConfiguration"], benchmark["effectiveConfiguration"])
            self.assertEqual(app["runtime"], benchmark["runtime"])
            self.assertEqual(benchmark["wordErrorRate"], 0.0)
            (record_path,) = runs.glob("*.json")
            record = json.loads(record_path.read_bytes())
            self.assertEqual(record["requestedConfiguration"], profile)
            self.assertEqual(record["effectiveConfiguration"]["computeType"], "int8_float32")
            self.assertIsNone(record["effectiveConfiguration"]["cpuThreads"])
            self.assertEqual(record["audioSha256"], hashlib.sha256(b"audio").hexdigest())
            self.assertEqual(record["modelSha256"], hashlib.sha256(b"weights").hexdigest())
            self.assertEqual(record["modelRevision"], "revision-test")
            self.assertEqual(record["metrics"]["segments"], 1)
            self.assertIsNone(record["metrics"]["queueMs"])
            self.assertGreaterEqual(record["metrics"]["modelLoadMs"], 0)
            self.assertGreaterEqual(record["metrics"]["inferenceMs"], 0)
            self.assertNotIn("transcript", record)

    def test_invalid_or_duplicate_profiles_are_rejected(self):
        original = json.loads(DEFAULT.read_bytes())
        for key, value in [("beamSize", True), ("temperatures", [2]), ("cpuThreads", 0), ("unknown", 1)]:
            with self.subTest(parameter=key):
                profile = json.loads(json.dumps(original))
                profile["fasterWhisper"][key] = value
                with self.assertRaises(ValueError):
                    asr.parse_profile(json.dumps(profile).encode())
        payload = DEFAULT.read_text(encoding="utf-8").replace('"language": "pt"', '"language": "pt", "language": "en"')
        with self.assertRaisesRegex(ValueError, "repetido"):
            asr.parse_profile(payload.encode())

    def test_invalid_profile_still_records_a_failed_run(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            profile = root / "broken.json"
            profile.write_text("{}", encoding="utf-8")
            runs = root / "runs"
            with contextlib.redirect_stderr(io.StringIO()):
                code, result = self.run_cli(["--profile", str(profile), "--runs-dir", str(runs)])
            self.assertEqual(code, 2)
            self.assertEqual(result["errorCode"], "invalidProfile")
            record = json.loads(next(runs.glob("*.json")).read_bytes())
            self.assertEqual(record["status"], "Failed")
            self.assertIsNone(record["effectiveConfiguration"])

    def test_catalog_resolves_additional_models_and_distinguishes_runtime(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            (root / "model-catalog.json").write_text(json.dumps({"schemaVersion": 1, "models": [
                {"id": "tiny-local", "runtime": "faster-whisper", "repository": "Systran/faster-whisper-tiny"},
                {"id": "ggml-only", "runtime": "whisper.net"},
            ]}), encoding="utf-8")
            with patch.object(asr, "__file__", str(root / "asr.py")):
                self.assertEqual(asr.resolve_repository("tiny-local"), "Systran/faster-whisper-tiny")
                with self.assertRaises(asr.AsrError) as rejected:
                    asr.resolve_repository("ggml-only")
                self.assertEqual(rejected.exception.code, "incompatibleModel")


if __name__ == "__main__":
    unittest.main()
