import hashlib
import importlib.util
import io
import json
from contextlib import nullcontext, redirect_stdout
from pathlib import Path
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


WORKER = Path(__file__).resolve().parents[2] / "Tools" / "MusicAudio" / "analyze_music.py"
SPEC = importlib.util.spec_from_file_location("panda_music_analysis", WORKER)
music = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(music)


class MusicWorkerChecks(unittest.TestCase):
    def run_analysis(self, args, *, swift_error=None, pesto_error=None):
        output = io.StringIO()
        with (patch("sys.argv", ["analyze_music.py", "--wav", "fixture.wav", *args]),
              patch.object(music, "load_mono_audio", return_value=([], 16000, 1.0)),
              patch.object(music, "highpass_filter", return_value=[]),
              patch.object(music, "run_swiftf0", return_value={"frames": []}, side_effect=swift_error),
              patch.object(music, "run_pesto", return_value={"frames": []}, side_effect=pesto_error),
              redirect_stdout(output)):
            exit_code = music.main()
        return exit_code, json.loads(output.getvalue())

    def test_all_requested_engines_fail(self):
        code, result = self.run_analysis(["--mode", "tuner"],
                                         swift_error=RuntimeError("A"), pesto_error=RuntimeError("B"))
        self.assertNotEqual(code, 0)
        self.assertEqual(result["status"], "Failed")
        self.assertEqual(result["engine_status"], {"swiftf0": "Failed", "pesto": "Failed"})
        self.assertEqual(len(result["warnings"]), 2)
        self.assertIsNone(result["tuner"])

    def test_partial_success_keeps_successful_output(self):
        code, result = self.run_analysis(["--mode", "tuner"], pesto_error=ImportError("pesto"))
        self.assertEqual(code, 0)
        self.assertEqual(result["status"], "PartialSuccess")
        self.assertEqual(result["engine_status"]["pesto"], "MissingDependency")
        self.assertIn("swiftf0", result["tuner"]["engines"])

    def test_empty_detections_are_valid(self):
        code, result = self.run_analysis(["--mode", "tuner", "--engines", "swiftf0"])
        self.assertEqual(code, 0)
        self.assertEqual(result["status"], "Completed")
        self.assertEqual(result["tuner"]["engines"]["swiftf0"]["frames"], [])

    def test_invalid_configuration_identifies_error(self):
        for args in (["--engines", "unknown"], ["--config-json", "[1]"], ["--config-json", "{"]):
            with self.subTest(args=args):
                code, result = self.run_analysis(args)
                self.assertNotEqual(code, 0)
                self.assertEqual(result["status"], "InvalidConfiguration")

    def test_btc_legacy_types_are_only_enabled_for_known_bytes(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "fixture.pt"
            path.write_bytes(b"verified fixture")
            known = hashlib.sha256(path.read_bytes()).hexdigest()
            dtype = type("Dtype", (), {"__init__": lambda self, _: None})
            multiarray = SimpleNamespace(scalar=lambda *args: None)
            numpy = SimpleNamespace(dtype=dtype, float64=float,
                                    _core=SimpleNamespace(), core=SimpleNamespace(multiarray=multiarray))
            observations = []
            contexts = []
            torch = SimpleNamespace(
                load=lambda stream, **options: observations.append((stream.read(), options)) or {},
                serialization=SimpleNamespace(safe_globals=lambda types: contexts.append(types) or nullcontext()),
            )
            with patch.object(music, "TRUSTED_LEGACY_BTC_SHA256", {known}):
                music.load_btc_checkpoint(path, torch, numpy)
                path.write_bytes(b"different fixture")
                music.load_btc_checkpoint(path, torch, numpy)
            self.assertEqual(len(contexts), 1)
            self.assertEqual(contexts[0][0][1], "numpy.core.multiarray.scalar")
            self.assertIs(contexts[0][0][0], multiarray.scalar)
            self.assertEqual([data for data, _ in observations], [b"verified fixture", b"different fixture"])
            self.assertTrue(all(options["weights_only"] for _, options in observations))

    def test_piano_identity_tracks_the_actual_checkpoint_without_inference(self):
        worker = WORKER.with_name("analyze_piano.py")
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "piano.pth"
            path.write_bytes(b"first checkpoint")
            command = [sys.executable, "-B", str(worker), "--mode", "identity", "--checkpoint", str(path)]
            first = json.loads(subprocess.run(command, check=True, capture_output=True).stdout)
            path.write_bytes(b"replacement checkpoint")
            second = json.loads(subprocess.run(command, check=True, capture_output=True).stdout)
            self.assertEqual(first["script_sha256"], hashlib.sha256(worker.read_bytes()).hexdigest())
            self.assertEqual(second["checkpoint_sha256"], hashlib.sha256(path.read_bytes()).hexdigest())
            self.assertNotEqual(first["checkpoint_sha256"], second["checkpoint_sha256"])


if __name__ == "__main__":
    unittest.main()
