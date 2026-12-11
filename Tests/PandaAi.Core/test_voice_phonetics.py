from importlib.util import find_spec
import json
from pathlib import Path
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
from contracts import DEFAULT_PROFILE, load_profile, sha256
from phonetics import INVENTORY, Coverage, analyze, coverage_class, ipa_tokens, read_source


class VoicePhoneticsTests(unittest.TestCase):
    def setUp(self):
        self.config = load_profile(DEFAULT_PROFILE)["fonetica"]

    def test_ipa_combines_affricates_nasal_vowels_and_ignores_stress(self):
        self.assertEqual(ipa_tokens([list("t͡ʃˈĩ dʒˈõː, pɐ̃ʊ̃!")]),
                         ["tʃ", "ĩ", "dʒ", "õ", "p", "ɐ̃", "ʊ̃"])
        self.assertEqual(ipa_tokens([list("t ʃ. d ʒ")]), ["t", "ʃ", "d", "ʒ"])

    def test_variants_are_visible_but_not_double_counted_as_core_units(self):
        counts = Coverage()
        counts.add(["tʃ", "ɪ", "ʊ̃", "j"], "teste", {"trecho": "x", "origem": "a"})
        data = counts.report(self.config)
        self.assertEqual(data["inventario"]["t"]["ocorrencias"], 1)
        self.assertEqual(data["inventario"]["ʃ"]["ocorrencias"], 0)
        self.assertEqual(data["inventario"]["ũ"]["ocorrencias"], 1)
        self.assertEqual(data["variantes_previstas"]["tʃ"], 1)
        self.assertEqual(len(data["inventario"]), len(INVENTORY))

    def test_threshold_counts_distinct_recordings_not_clips(self):
        scores = Coverage()
        for clip in range(10):
            scores.add(["ʎ"], "milho", {"trecho": str(clip), "origem": "a"})
        result = scores.report(self.config)["inventario"]["ʎ"]
        self.assertEqual((result["ocorrencias"], result["gravacoes"]), (10, 1))
        self.assertEqual(result["status"], "pouco_representado")
        self.assertEqual(coverage_class(10, 3, self.config), "representado")
        self.assertEqual(coverage_class(0, 0, self.config), "ausente")

    def test_text_alignment_and_consensus_remain_separate(self):
        def word(text, aligned):
            return {"palavra": text, "status": "alinhado" if aligned else "sem_alinhamento",
                    "inicio_segundos": 0 if aligned else None, "fim_segundos": 1 if aligned else None}
        rows = [{"trecho": "a", "origem": "primeira", "principal": "a", "status_transcricao": "consenso_textual",
                 "hipoteses": {"a": {"palavras": [word("a", True), word("b", False)]}}},
                {"trecho": "b", "origem": "segunda", "principal": "a", "status_transcricao": "revisao",
                 "hipoteses": {"a": {"palavras": [word("b", True)]}}}]
        scores, records, unknown = analyze({"trechos": rows}, list, self.config)
        self.assertEqual([subset["inventario"]["b"]["ocorrencias"] for subset in scores.values()], [2, 1, 0])
        self.assertEqual(records[0]["palavras"][1]["status_alinhamento"], "sem_alinhamento")
        self.assertEqual(unknown, {})

    def test_report_hash_is_checked(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            report = root / "alinhamento.json"
            data = {"versao_contrato": 1, "tipo": "alinhamento-forcado-voz", "trechos": []}
            report.write_text(json.dumps(data), encoding="utf-8")
            (root / "execucao.json").write_text(json.dumps({"versao_contrato": 1, "tipo": "execucao-voz",
                "etapa": "alinhar", "status": "concluida", "artefatos": {report.name: sha256(report)}}), encoding="utf-8")
            self.assertEqual(read_source(root), data)
            report.write_text("{}", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "alinhamento íntegro"):
                read_source(root)

    @unittest.skipUnless(find_spec("piper") is not None, "Integração requer Piper/eSpeak.")
    def test_espeak_ptbr_produces_expected_nasal_and_palatal_targets(self):
        from piper.phonemize_espeak import EspeakPhonemizer
        engine = EspeakPhonemizer()
        nasal = ipa_tokens(engine.phonemize("pt-br", "cinto sento santo sondo sunto"))
        self.assertTrue({"ĩ", "ẽ", "ɐ̃", "õ", "ũ"} <= set(nasal))
        palatal = ipa_tokens(engine.phonemize("pt-br", "vizinho milho tia dia"))
        self.assertTrue({"ɲ", "ʎ", "tʃ", "dʒ"} <= set(palatal))


if __name__ == "__main__":
    unittest.main()
