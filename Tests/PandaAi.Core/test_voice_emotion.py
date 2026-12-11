from importlib.util import find_spec
from pathlib import Path
import sys
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
if find_spec("scipy") is not None:
    import numpy as np
    from contracts import DEFAULT_PROFILE, load_profile
    from emotion import acoustic_styles, classify_windows, flag_dominant_class, summarize, title_hints


@unittest.skipUnless(find_spec("scipy") is not None, "A classificação requer NumPy e SciPy.")
class VocalEmotionTests(unittest.TestCase):
    def setUp(self):
        self.options = load_profile(DEFAULT_PROFILE)["emocao"]

    def window(self, start, end, happy):
        return {"inicio_segundos": start, "fim_segundos": end,
                "escores": {"alegria": happy, "tristeza": 1 - happy},
                "classe": "alegria" if happy > 0.5 else "tristeza"}

    def test_duration_weighted_label_and_confident_agreement(self):
        result = summarize([self.window(0, 2, 0.8), self.window(2, 8, 0.96)],
                           title_hints("5. Alegria descontraída.mp3"), self.options)
        self.assertEqual(result["status"], "sugestao_consistente")
        self.assertEqual(result["emocao_sugerida"], "alegria")
        self.assertAlmostEqual(result["escores"]["alegria"], 0.92)

    def test_close_scores_and_low_confidence_are_routed_to_review(self):
        result = summarize([self.window(0, 3, 0.55)], title_hints("origem.wav"), self.options)
        self.assertEqual(result["status"], "revisao")
        self.assertCountEqual(result["motivos_revisao"], ["escore_acustico_baixo", "classes_proximas"])

    def test_confident_disagreement_and_transition_are_recorded_separately(self):
        hints = title_hints("40. Da tristeza profunda à esperança luminosa.mp3")
        result = summarize([self.window(0, 2, 0.15), self.window(2, 8, 0.95)], hints, self.options)
        self.assertEqual(result["status"], "revisao")
        self.assertEqual(result["emocao_sugerida"], "alegria")
        self.assertTrue({"transicao_indicada_na_origem", "mudanca_entre_janelas",
                         "diverge_da_indicacao_da_origem"} <= set(result["motivos_revisao"]))

    def test_style_from_title_remains_distinct_from_measured_style(self):
        hints = title_hints("6. Tristeza profunda com sussurro e pausa longa.mp3")
        self.assertEqual(hints["emocoes_compativeis"], ["tristeza"])
        self.assertCountEqual(hints["estilos_indicados"], ["sussurro", "pausa_longa"])
        styles = acoustic_styles({"energia_ativa_dbfs": -30}, {"energia_ativa_dbfs": {"mediana": -18, "escala_mad": 4}}, 1.5)
        self.assertEqual(styles, [{"estilo": "suave", "indicador": "energia_ativa_dbfs", "desvio_robusto": -3}])
        self.assertEqual(acoustic_styles({}, {}, 1.5), [])

    def test_windows_cover_audio_without_exceeding_model_limit(self):
        def predict(_):
            return {"alegria": 0.8, "tristeza": 0.2}
        windows = classify_windows(np.full(18500, 0.1), 1000, predict, self.options)
        self.assertEqual(windows[0]["inicio_segundos"], 0.0)
        self.assertEqual(windows[-1]["fim_segundos"], 18.5)
        for left, right in zip(windows, windows[1:]):
            self.assertEqual(left["fim_segundos"], right["inicio_segundos"])
        self.assertTrue(all(1.5 <= row["fim_segundos"] - row["inicio_segundos"] <= 8 for row in windows))

    def test_silence_and_short_windows_abstain_without_calling_classifier(self):
        for pcm, reason in ((np.zeros(2000), "energia_insuficiente"),
                            (np.ones(1000), "duracao_insuficiente")):
            with self.subTest(reason=reason):
                def fail(_):
                    self.fail("inferência inesperada")
                windows = classify_windows(pcm, 1000, fail, self.options)
                self.assertEqual(windows[0]["motivo"], reason)
                result = summarize(windows, title_hints("origem.wav"), self.options)
                self.assertIsNone(result["emocao_sugerida"])
                self.assertEqual(result["status"], "revisao")

    def test_dominant_class_requires_support_from_origin(self):
        rows = [{"emocao_sugerida": label, "indicacao_da_origem": title_hints(origin),
                 "motivos_revisao": [], "status": "sugestao_consistente"}
                for label, origin in (("raiva", "Raiva intensa.wav"), ("raiva", "Cena 2.wav"),
                                      ("alegria", "Cena 3.wav"))]
        self.assertIsNone(flag_dominant_class(rows, 0.8))
        self.assertEqual(flag_dominant_class(rows, 0.55)["classe"], "raiva")
        self.assertEqual([row["status"] for row in rows], ["sugestao_consistente", "revisao", "sugestao_consistente"])


if __name__ == "__main__":
    unittest.main()
