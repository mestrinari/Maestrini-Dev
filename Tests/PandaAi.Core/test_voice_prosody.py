from importlib.util import find_spec
from pathlib import Path
import sys
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
if find_spec("scipy") is not None:
    import numpy as np
    from contracts import DEFAULT_PROFILE, load_profile
    from prosody import OUTLIER_SCALES, acoustics, outliers, pitch_summary, rhythm, speaker_scores


@unittest.skipUnless(find_spec("scipy") is not None, "A análise exige NumPy e SciPy.")
class VoiceProsodyTests(unittest.TestCase):
    def setUp(self):
        self.profile = load_profile(DEFAULT_PROFILE)["prosodia"]

    def test_energy_and_pauses_distinguish_silence_edges_and_internal_pause(self):
        rate = 16000
        tone = 0.25 * np.sin(2 * np.pi * 125 * np.arange(rate // 2) / rate)
        pcm = np.r_[np.zeros(3200), tone, np.zeros(3200), tone, np.zeros(3200)].reshape(-1, 1)
        energy, _, _ = acoustics(pcm, rate, self.profile)
        self.assertAlmostEqual(energy["rms_ativo_dbfs"], -15.05, delta=0.1)
        self.assertAlmostEqual(energy["segundos_ativos"], 1.0)
        self.assertAlmostEqual(energy["segundos_pausas_internas"], 0.2)
        self.assertEqual([p["tipo"] for p in energy["pausas"]], ["inicio", "interna", "fim"])

    def test_pitch_rejects_low_confidence_and_silent_frames(self):
        times = np.array([0.01, 0.03, 0.05, 0.07])
        pitch = pitch_summary(times, np.array([110., 440., 220., 300.]), np.array([0.95, 0.1, 0.95, 0.95]),
                              np.array([True, True, True, False]), 0.02, 0.08, self.profile)
        self.assertEqual(pitch["mediana_hz"], 165)
        self.assertEqual(pitch["proporcao_vozeada"], 0.5)
        self.assertEqual([frame[1] for frame in pitch["contorno"]], [110., 220.])

    def test_digital_silence_does_not_get_pitch_or_energy_level(self):
        energy, active, step = acoustics(np.zeros((1600, 1)), 16000, self.profile)
        self.assertIsNone(energy["rms_dbfs"])
        self.assertEqual(energy["segundos_ativos"], 0)
        pitch = pitch_summary(np.array([0.01]), np.array([220.]), np.array([0.95]), active, step, 0.1, self.profile)
        self.assertIsNone(pitch["mediana_hz"])
        self.assertEqual(pitch["proporcao_vozeada"], 0)

    def test_rhythm_requires_alignment_coverage(self):
        full = {"palavras": [{"status": "alinhado"}] * 4}
        pace = rhythm(full, 2, 1, 0.75)
        self.assertEqual(pace["palavras_por_segundo"], 2)
        self.assertEqual(pace["palavras_por_segundo_ativo"], 4)
        partial = {"palavras": full["palavras"] + [{"status": "sem_alinhamento"}] * 2}
        self.assertIsNone(rhythm(partial, 2, 1, 0.75)["palavras_por_segundo"])

    def test_identity_excludes_own_origin_and_flags_divergence(self):
        rows = [{"trecho": str(i), "origem": str(i), "numero_origem": i, "identidade": {}, "alertas": [],
                 "indicadores": dict.fromkeys(OUTLIER_SCALES)} for i in range(4)]
        vectors = {str(i): np.array([1., 0.]) for i in range(3)}
        vectors["3"] = np.array([0., 1.])
        speaker_scores(rows, vectors, [0, 1, 2])
        self.assertEqual(rows[0]["identidade"]["referencias"], 2)
        self.assertEqual(rows[3]["identidade"]["referencias"], 3)
        self.assertAlmostEqual(rows[0]["identidade"]["similaridade_cosseno"], 1)
        outliers(rows, 3.5)
        self.assertEqual([flag["indicador"] for flag in rows[3]["alertas"]], ["similaridade_vocal"])
        self.assertEqual(rows[0]["alertas"], [])
        self.assertEqual(len(rows), 4)

    @unittest.skipUnless(find_spec("swift_f0") is not None, "Teste real requer SwiftF0.")
    def test_swiftf0_detects_known_fundamentals(self):
        from swift_f0 import SwiftF0
        detector = SwiftF0(threads=1, spin=False)
        rate = 16000
        for expected in (110, 220):
            with self.subTest(expected=expected):
                times = np.arange(rate, dtype=np.float32) / rate
                tone = sum(0.15 / harmonic * np.sin(2 * np.pi * expected * harmonic * times)
                           for harmonic in range(1, 5))
                _, active, step = acoustics(tone.reshape(-1, 1), rate, self.profile)
                result = detector.detect(tone, rate)
                pitch = pitch_summary(result.timestamps, result.pitch_hz, result.confidence, active, step, 1, self.profile)
                self.assertAlmostEqual(pitch["mediana_hz"], expected, delta=6)


if __name__ == "__main__":
    unittest.main()
