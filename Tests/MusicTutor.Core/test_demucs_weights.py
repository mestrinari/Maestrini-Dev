import hashlib
import importlib.util
import os
import tempfile
import types
import unittest
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path
from unittest.mock import patch

WORKER = Path(__file__).resolve().parents[2] / "Tools" / "MusicAudio" / "separate_stems.py"
SPEC = importlib.util.spec_from_file_location("separate_stems", WORKER)
worker = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(worker)


class DemucsWeightsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.configured = self.root / "configured" / "hub"
        self.home = self.root / "home"

    def write_weights(self, hub, model="htdemucs_6s", content=b"weights"):
        path = hub / "checkpoints" / worker.CHECKPOINT_FILES[model]
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
        return path

    def test_fallback_and_configured_priority(self):
        fallback = self.write_weights(self.home / ".cache" / "torch" / "hub")
        with patch.object(Path, "home", return_value=self.home), patch.dict(os.environ, {"XDG_CACHE_HOME": ""}):
            self.assertEqual(worker.local_weights("htdemucs_6s", self.configured), fallback)
            preferred = self.write_weights(self.configured)
            self.assertEqual(worker.local_weights("htdemucs_6s", self.configured), preferred)
            preferred.write_bytes(b"")
            self.assertEqual(worker.local_weights("htdemucs_6s", self.configured), fallback)

    def test_xdg_cache_and_identity(self):
        xdg = self.root / "xdg"
        checkpoint = self.write_weights(xdg / "torch" / "hub")
        with patch.object(Path, "home", return_value=self.home), patch.dict(os.environ, {"XDG_CACHE_HOME": str(xdg)}):
            self.assertEqual(worker.local_weights("htdemucs_6s", self.configured), checkpoint)
        with patch.object(worker.metadata, "version", return_value="test"):
            identity = worker.describe_identity(checkpoint)
        self.assertEqual(identity["weights_sha256"], hashlib.sha256(b"weights").hexdigest())

    def test_separation_uses_the_hub_returned_by_fallback(self):
        checkpoint = self.write_weights(self.home / ".cache" / "torch" / "hub")
        source = self.root / "music.wav"
        source.touch()
        output = self.root / "out"
        calls = []
        fake_hub = types.ModuleType("torch.hub")
        fake_hub.set_dir = calls.append
        fake_demucs = types.ModuleType("demucs.separate")

        def separate(args):
            self.assertEqual(calls, [str(checkpoint.parent.parent)])
            self.assertEqual(args[1], "htdemucs_6s")
            folder = output / "htdemucs_6s" / "music"
            folder.mkdir(parents=True)
            (folder / "piano.wav").touch()

        fake_demucs.main = separate
        with patch.dict("sys.modules", {"torch.hub": fake_hub, "demucs.separate": fake_demucs}):
            result = worker.run_separate(str(source), str(output), "htdemucs_6s", checkpoint)

        self.assertEqual(result["stems"][0]["name"], "piano")

    def test_missing_checkpoint_has_concise_error_and_checks_correct_model(self):
        self.write_weights(self.configured, "htdemucs")
        stderr = StringIO()
        with patch.object(Path, "home", return_value=self.home), patch.dict(os.environ, {"XDG_CACHE_HOME": ""}), \
             patch("sys.argv", ["worker", "--mode", "identity", "--cache-dir", str(self.configured.parent)]), \
             redirect_stderr(stderr):
            self.assertEqual(worker.main(), 1)
        self.assertIn(worker.CHECKPOINT_FILES["htdemucs_6s"], stderr.getvalue())
        self.assertNotIn("Traceback", stderr.getvalue())

    def test_ft_requires_all_four_checkpoints_and_hashes_every_model(self):
        first = self.write_weights(self.configured, "htdemucs_ft")
        with patch.object(Path, "home", return_value=self.home), patch.dict("sys.modules", {"huggingface_hub": None}):
            with self.assertRaises(worker.MissingDemucsWeights):
                worker.local_weights("htdemucs_ft", self.configured)
            for filename in worker.FT_CHECKPOINT_FILES[1:]:
                (first.parent / filename).write_bytes(filename.encode())
            self.assertEqual(worker.local_weights("htdemucs_ft", self.configured), first)
            with patch.object(worker.metadata, "version", return_value="test"):
                before = worker.describe_identity(first)
                (first.parent / worker.FT_CHECKPOINT_FILES[-1]).write_bytes(b"new model")
                after = worker.describe_identity(first)
            self.assertNotEqual(before["weights_sha256"], after["weights_sha256"])

    def test_official_safetensors_cache_is_supported_without_downloading(self):
        snapshot = self.root / "snapshot"
        snapshot.mkdir()
        for filename in worker.FT_CHECKPOINT_FILES:
            (snapshot / (filename.split('-')[0] + '.safetensors')).write_bytes(b"cached model")
        (snapshot / 'htdemucs_ft.yaml').write_text("models: []")
        def cached(repo, filename, local_files_only):
            self.assertTrue(local_files_only)
            return str(snapshot / filename)
        with patch.object(Path, "home", return_value=self.home), patch.dict("sys.modules", {"huggingface_hub": types.SimpleNamespace(hf_hub_download=cached)}):
            self.assertEqual(worker.local_weights("htdemucs_ft", self.configured).suffix, '.safetensors')


if __name__ == "__main__":
    unittest.main()
