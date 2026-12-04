import importlib.util
from pathlib import Path
import tempfile
import unittest

import numpy as np
import soundfile as sf

SCRIPT = Path(__file__).resolve().parents[2] / "Tools/MusicAudio/separate_guitar_timbres.py"
spec = importlib.util.spec_from_file_location("guitar_timbres", SCRIPT)
worker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(worker)


class GuidedGuitarTests(unittest.TestCase):
    rate = 16000

    def test_recovers_two_overlapping_sources_and_preserves_stereo_and_duration(self):
        t = np.arange(6 * self.rate + 137) / self.rate
        a = (0.23 * np.sin(2 * np.pi * 250 * t) + 0.07 * np.sin(2 * np.pi * 500 * t)) * (t < 2)
        b = (0.20 * np.sin(2 * np.pi * 1875 * t) + 0.07 * np.sin(2 * np.pi * 3750 * t)) * (t >= 2)
        overlap = t >= 4
        a += overlap * 0.21 * np.sin(2 * np.pi * 250 * t)
        expected_a = np.stack((a, 0.4 * a), axis=1)
        expected_b = np.stack((0.35 * b, b), axis=1)
        mix = expected_a + expected_b
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "input.wav"
            out_a, out_b = Path(temporary) / "a.wav", Path(temporary) / "b.wav"
            sf.write(path, mix, self.rate, subtype="FLOAT")
            with (sf.SoundFile(path) as audio, sf.SoundFile(path) as original,
                  sf.SoundFile(out_a, "w", self.rate, 2, subtype="FLOAT") as first,
                  sf.SoundFile(out_b, "w", self.rate, 2, subtype="FLOAT") as second):
                worker.separate(audio, original, first, second, (0.25, 1.75), (2.25, 3.75))
            result_a, rate_a = sf.read(out_a)
            result_b, rate_b = sf.read(out_b)
            self.assertEqual((rate_a, rate_b), (self.rate, self.rate))
            self.assertEqual(result_a.shape, mix.shape)
            self.assertEqual(result_b.shape, mix.shape)
            np.testing.assert_allclose(result_a + result_b, mix, atol=2e-7)
            steady = t > 4.2
            self.assertLess(np.linalg.norm((result_a - expected_a)[steady]), 0.10 * np.linalg.norm(expected_a[steady]))
            self.assertLess(np.linalg.norm((result_b - expected_b)[steady]), 0.10 * np.linalg.norm(expected_b[steady]))

    def test_suggestions_abstain_for_one_pattern_and_find_repeated_distinct_patterns(self):
        t = np.arange(self.rate * 12) / self.rate
        one = 0.3 * np.sin(2 * np.pi * t * 250)
        two = np.where((t // 3).astype(int) % 2 == 0, one, 0.3 * np.sin(2 * np.pi * t * 1875))
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "input.wav"
            sf.write(path, one, self.rate, subtype="FLOAT")
            with sf.SoundFile(path) as audio:
                self.assertIsNone(worker.suggest(audio)["references"])
            sf.write(path, two, self.rate, subtype="FLOAT")
            with sf.SoundFile(path) as audio:
                references = worker.suggest(audio)["references"]
                self.assertIsNotNone(references)
                worker.check_ranges(audio, references[:2], references[2:])
                with self.assertRaisesRegex(ValueError, "sobreposição"):
                    worker.check_ranges(audio, (0, 2), (1, 3))


if __name__ == "__main__":
    unittest.main()
