import importlib.util
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np
import soundfile as sf
from scipy.signal import resample_poly

TOOLS = Path(__file__).resolve().parents[2] / "Tools/MusicAudio"
sys.path.insert(0, str(TOOLS))
spec = importlib.util.spec_from_file_location("guitar_banquet", TOOLS / "separate_guitar_banquet.py")
worker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(worker)


class BanquetAdapterTests(unittest.TestCase):
    def test_cpu_calls_use_two_queries_and_publish_aligned_preview(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            output = root / "output"
            output.mkdir()
            (root / "train.py").touch()
            (root / "expt").mkdir()
            (root / "expt/bandit-everything-test.yml").touch()
            weights = root / "local.ckpt"
            weights.touch()
            input_path = root / "mixed.wav"
            rate = 8000
            model_rate = 44100
            original = np.repeat([0.2, 0.4, 0.6, 0.8], rate).astype(np.float32)
            sf.write(input_path, original, rate, subtype="FLOAT")
            calls = []

            def fake_inference(**kwargs):
                self.assertFalse(kwargs["use_cuda"])
                self.assertEqual(kwargs["batch_size"], 1)
                self.assertEqual(Path(kwargs["ckpt_path"]), weights)
                audio, audio_rate = sf.read(kwargs["input_path"], always_2d=True)
                query, query_rate = sf.read(kwargs["query_path"], always_2d=True)
                self.assertEqual((audio_rate, query_rate), (model_rate, model_rate))
                self.assertEqual(audio.shape, (model_rate * 30, 2))
                self.assertEqual(query.shape, (model_rate, 2))
                scale = float(np.mean(query[100:-100]))
                calls.append(scale)
                sf.write(kwargs["output_path"], audio * scale, audio_rate, subtype="FLOAT")

            def backend(repo, work, threads, hop):
                self.assertEqual((threads, hop), (4, 1.5))
                self.assertEqual(repo, root)
                return fake_inference, work / "preview.yml"

            frames = worker.separate(input_path, output, root, weights, (0, 1, 1, 2), 2, 1, backend, threads=4, hop=1.5)
            np.testing.assert_allclose(calls, [0.2, 0.4], atol=1e-5)
            self.assertEqual(frames, len(original))
            for label, scale in zip(("a", "b"), calls):
                samples, output_rate = sf.read(output / f"guitarra-{label}.wav")
                self.assertEqual(output_rate, rate)
                self.assertEqual(samples.shape, original.shape)
                expected = np.zeros_like(original)
                model_segment = resample_poly(original[2 * rate:3 * rate], 441, 80)
                expected[2 * rate:3 * rate] = resample_poly(model_segment * scale, 80, 441)
                np.testing.assert_allclose(samples, expected, atol=1e-7)
            self.assertEqual(len(list(output.iterdir())), 2)

    def test_offline_guard_rejects_missing_auxiliary_weights(self):
        with self.assertRaisesRegex(RuntimeError, "openmic.pt"):
            worker.blocked_download("https://example.com/cache/openmic.pt?ignored=true")


if __name__ == "__main__":
    unittest.main()
