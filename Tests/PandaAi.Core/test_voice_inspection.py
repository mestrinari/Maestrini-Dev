from pathlib import Path
import shutil
import sys
import tempfile
import unittest
import wave


try:
    import numpy as np
except ModuleNotFoundError:
    np = None

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
if np is not None:
    from contracts import DEFAULT_PROFILE, load_profile, sha256
    from inspection import inspect_file


@unittest.skipUnless(np is not None and shutil.which("ffmpeg") and shutil.which("ffprobe"),
                     "Os testes acústicos requerem NumPy, FFmpeg e FFprobe.")
class AcousticDetectorTests(unittest.TestCase):
    rate = 22050

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "sintetico.wav"
        self.profile = load_profile(DEFAULT_PROFILE)

    def tone(self, amplitude, seconds=1):
        return amplitude * np.sin(2 * np.pi * 1000 * np.arange(int(seconds * self.rate)) / self.rate)

    def write(self, samples):
        channels = 1 if samples.ndim == 1 else samples.shape[1]
        with wave.open(str(self.path), "wb") as stream:
            stream.setparams((channels, 2, self.rate, 0, "NONE", "not compressed"))
            stream.writeframes(np.clip(samples * 32768, -32768, 32767).astype("<i2").tobytes())

    def measure(self, expected_seconds=None):
        return inspect_file(self.path, sha256(self.path), expected_seconds, self.profile)

    def test_tone_has_expected_peak_rms_and_valid_loudness(self):
        self.write(self.tone(0.25))
        row = self.measure(1.0)
        self.assertEqual(row["status"], "aprovado")
        self.assertAlmostEqual(row["por_canal"][0]["pico_dbfs"], -12.04, places=1)
        self.assertAlmostEqual(row["por_canal"][0]["rms_dbfs"], -15.05, places=1)
        self.assertAlmostEqual(row["metricas"]["true_peak_dbtp"], -12.0, delta=0.4)
        self.assertTrue(-20 < row["metricas"]["lufs_integrado"] < -11)

    def test_clipping_and_dc_do_not_cancel_between_channels(self):
        tone = self.tone(1.3)
        self.write(np.column_stack((tone + 0.07, -tone - 0.07)))
        row = self.measure()
        self.assertEqual(row["status"], "revisao")
        self.assertTrue({"amostras_no_limiar_clipping", "dc_offset", "canais_diferentes_de_mono",
                         "pico_amostra_alto", "true_peak_alto"} <= set(row["alertas"]))
        left, right = row["por_canal"]
        self.assertGreater(left["dc_fs"], 0.005)
        self.assertLess(right["dc_fs"], -0.005)
        self.assertGreater(left["proporcao_no_limiar_clipping"], 0.1)

    def test_silence_and_suspected_dropout(self):
        signal = self.tone(0.25)
        signal[int(0.40 * self.rate):int(0.48 * self.rate)] = 0
        self.write(signal)
        row = self.measure()
        event, = row["por_canal"][0]["dropouts_suspeitos"]
        self.assertAlmostEqual(event["inicio_segundos"], 0.4, delta=0.021)
        self.assertAlmostEqual(event["fim_segundos"], 0.48, delta=0.021)
        self.assertIn("dropout_suspeito", row["alertas"])
        self.write(np.zeros_like(signal))
        silent = self.measure()
        self.assertEqual(silent["status"], "bloqueado")
        self.assertIn("pcm_silencioso", silent["bloqueios"])
        self.assertEqual(silent["por_canal"][0]["proporcao_silencio"], 1.0)
        self.assertEqual(silent["por_canal"][0]["dropouts_suspeitos"], [])
        self.assertIsNone(silent["metricas"]["lufs_integrado"])

    def test_estimates_snr_only_when_quiet_and_active_windows_exist(self):
        self.write(self.tone(0.03))
        self.assertIsNone(self.measure()["por_canal"][0]["snr_estimado_db"])
        rng = np.random.default_rng(7)
        self.write(np.r_[rng.normal(0, 0.004, self.rate), self.tone(0.03)])
        row = self.measure()
        self.assertAlmostEqual(row["por_canal"][0]["snr_estimado_db"], 14.5, delta=1)
        self.assertIn("snr_estimado_baixo", row["alertas"])
        self.assertIn("silencio_elevado", row["alertas"])

    def test_blocks_hash_mismatch_and_expected_duration_mismatch(self):
        self.write(self.tone(0.25))
        mismatch = inspect_file(self.path, "0" * 64, None, self.profile)
        self.assertEqual(mismatch["status"], "bloqueado")
        self.assertIsNone(mismatch["metricas"])
        self.assertIn("SHA-256", mismatch["erro"])
        self.assertIn("duracao_incompativel", self.measure(1.5)["bloqueios"])

    def test_blocks_invalid_and_truncated_audio(self):
        self.path.write_bytes(b"not a WAV")
        self.assertEqual(self.measure()["status"], "bloqueado")
        self.write(self.tone(0.25))
        data = self.path.read_bytes()
        self.path.write_bytes(data[:len(data) // 2])
        self.assertEqual(self.measure(1)["status"], "bloqueado")


if __name__ == "__main__":
    unittest.main()
