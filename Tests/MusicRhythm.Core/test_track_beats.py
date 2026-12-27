"""Worker contract tests without Torch, Beat This! weights, or librosa."""

from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from types import ModuleType, SimpleNamespace
import unittest
from unittest.mock import Mock, patch


worker_path = Path(__file__).resolve().parents[2] / "Tools/MusicAudio/track_beats.py"
spec = spec_from_file_location("track_beats", worker_path)
worker = module_from_spec(spec)
spec.loader.exec_module(worker)


class BeatWorkerChecks(unittest.TestCase):
    def test_cpu_modes_preserve_beat_and_downbeat_order(self):
        signal = Mock()
        signal.__len__ = Mock(return_value=40)
        signal.mean.return_value = [0] * 40
        percussive = [1] * 40
        predictor = Mock(return_value=([0, 0.5, 1, 2, 2.5], [0, 1, 1.75]))
        factory = Mock(return_value=predictor)
        soundfile = SimpleNamespace(read=Mock(return_value=(signal, 20)))
        hpss = Mock(return_value=([0] * 40, percussive))
        beat_this = ModuleType("beat_this")
        beat_this.__path__ = []
        with TemporaryDirectory() as directory, patch.dict(sys.modules, {
            "beat_this": beat_this, "beat_this.inference": SimpleNamespace(Audio2Beats=factory),
            "soundfile": soundfile, "librosa": SimpleNamespace(effects=SimpleNamespace(hpss=hpss)),
        }):
            checkpoint = Path(directory) / "final0.ckpt"
            checkpoint.write_bytes(b"weights")
            direct = worker.track("input.wav", checkpoint, "direct")
            predictor.assert_called_once_with(signal, 20)
            hpss.assert_not_called()
            filtered = worker.track("input.wav", checkpoint, "hpss")
            predictor.assert_called_with(percussive, 20)
            hpss.assert_called_once_with(signal.mean.return_value)

        options = factory.call_args.kwargs.copy()
        file = options.pop("checkpoint_path")
        self.assertTrue(file.closed)
        self.assertEqual(Path(file.name), checkpoint)
        self.assertEqual(options, {"device": "cpu", "float16": False, "dbn": False})
        self.assertEqual(direct["beats"], [0, 0.5, 1])
        self.assertEqual(direct["downbeats"], [0, 1])
        self.assertEqual(direct["durationSeconds"], 2)
        self.assertEqual(filtered["source"], "hpss")

    def test_checkpoint_check_loads_without_audio(self):
        with patch.object(worker, "load_local_model") as load, patch.object(worker.metadata, "version", return_value="1.0"):
            result = worker.check_checkpoint(Path("local.ckpt"))
        load.assert_called_once_with(Path("local.ckpt"))
        self.assertEqual(result, {"schemaVersion": 1, "device": "cpu", "beatThisVersion": "1.0", "torchVersion": "1.0"})

    def test_environment_identity_includes_hpss_dependencies_only_when_needed(self):
        with patch.object(worker.metadata, "version", return_value="1.0"):
            self.assertNotIn("librosa", worker.describe("direct"))
            self.assertIn("librosa", worker.describe("hpss"))


if __name__ == "__main__":
    unittest.main()
