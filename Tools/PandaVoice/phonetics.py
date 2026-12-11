"""Cobertura de unidades fonéticas previstas pelo eSpeak pt-BR."""

from collections import Counter, defaultdict
import csv
from functools import cache
import json
import unicodedata

from contracts import VERSION, read_json, require, sha256


GROUPS = {
    "vogal_oral": "i e ɛ a ɔ o u".split(),
    "vogal_nasalizada": "ĩ ẽ ɐ̃ õ ũ".split(),
    "consoante": "p b t d k ɡ f v s z ʃ ʒ m n ɲ l ʎ ɾ x".split(),
}
INVENTORY = {phone: category for category, phones in GROUPS.items() for phone in phones}
FOLD = {"ɪ": "i", "ʊ": "u", "ɐ": "a", "g": "ɡ", "tʃ": "t", "dʒ": "d",
        "ɪ̃": "ĩ", "ɛ̃": "ẽ", "ã": "ɐ̃", "ɔ̃": "õ", "ʊ̃": "ũ"}
VARIANTS = {"tʃ", "dʒ", "j", "w", "ɪ", "ʊ", "ɐ", "ɫ", "ŋ", "ɪ̃", "ʊ̃"}
MODIFIERS = {"ˈ", "ˌ", "ː", "ˑ", "ʲ", "ʷ", "ʰ"}
SUBSETS = ("texto_principal", "palavras_alinhadas", "consenso_alinhado")


def ipa_tokens(sentences):
    """Agrupa nasalização e africadas antes de remover diacríticos auxiliares."""
    result = []
    for sequence in sentences:
        units = []
        for char in unicodedata.normalize("NFD", "".join(sequence)):
            if char not in MODIFIERS and unicodedata.category(char).startswith("L"):
                units.append(char)
            elif char == "\u0303" and units and units[-1]:
                units[-1] += char
            elif char in MODIFIERS - {"ˈ", "ˌ"} or unicodedata.category(char).startswith("M"):
                continue
            else:
                units.append(None)
        index = 0
        while index < len(units):
            token = units[index]
            if index + 1 < len(units) and (token, units[index + 1]) in (("t", "ʃ"), ("d", "ʒ")):
                result.append(token + units[index + 1])
                index += 2
            else:
                if token is not None:
                    result.append(token)
                index += 1
    return result


def coverage_class(count, recordings, config):
    if not count:
        return "ausente"
    if count < config["min_ocorrencias"] or recordings < config["min_gravacoes"]:
        return "pouco_representado"
    return "representado"


class Coverage:
    def __init__(self):
        self.counts = Counter()
        self.surface = Counter()
        self.origins = defaultdict(set)
        self.clips = defaultdict(set)
        self.words = defaultdict(set)
        self.examples = defaultdict(dict)

    def add(self, tokens, word, row):
        self.surface.update(tokens)
        for phone in (FOLD.get(token, token) for token in tokens):
            if phone not in INVENTORY:
                continue
            self.counts[phone] += 1
            self.origins[phone].add(row["origem"])
            self.clips[phone].add(row["trecho"])
            self.words[phone].add(word)
            if len(self.examples[phone]) < 5:
                self.examples[phone].setdefault(word, row["trecho"])

    def report(self, config):
        rows = {}
        for phone, category in INVENTORY.items():
            counts, origins = self.counts[phone], len(self.origins[phone])
            rows[phone] = {"grupo": category, "ocorrencias": counts, "gravacoes": origins,
                           "trechos": len(self.clips[phone]), "palavras_distintas": len(self.words[phone]),
                           "status": coverage_class(counts, origins, config), "exemplos": self.examples[phone]}
        return {"inventario": rows, "distribuicao": dict(Counter(row["status"] for row in rows.values())),
                "simbolos_previstos": dict(self.surface),
                "variantes_previstas": {phone: self.surface[phone] for phone in sorted(VARIANTS)},
                "simbolos_fora_do_inventario": {p: n for p, n in self.surface.items()
                                                if FOLD.get(p, p) not in INVENTORY and p not in VARIANTS}}


def read_source(directory):
    report = directory / "alinhamento.json"
    execution = read_json(directory / "execucao.json")
    require(execution.get("versao_contrato") == VERSION and execution.get("tipo") == "execucao-voz"
            and execution.get("etapa") == "alinhar" and execution.get("status") == "concluida"
            and execution.get("artefatos", {}).get(report.name) == sha256(report), "alinhamento íntegro")
    data = read_json(report)
    require(data.get("versao_contrato") == VERSION and data.get("tipo") == "alinhamento-forcado-voz",
            "contrato de alinhamento")
    return data


def analyze(data, phonemize, config):
    scores = {name: Coverage() for name in SUBSETS}
    records, seen = [], set()
    no_tokens = Counter()
    for row in data["trechos"]:
        clip = row["trecho"]
        require(clip not in seen, "trecho duplicado")
        seen.add(clip)
        hypothesis = row["hipoteses"][row["principal"]]
        words = []
        for word in hypothesis["palavras"]:
            text = word["palavra"]
            tokens = phonemize(text)
            if not tokens:
                no_tokens[text] += 1
            scores["texto_principal"].add(tokens, text, row)
            if word["status"] == "alinhado":
                scores["palavras_alinhadas"].add(tokens, text, row)
                if row["status_transcricao"] == "consenso_textual":
                    scores["consenso_alinhado"].add(tokens, text, row)
            words.append({"palavra": text, "ipa_previsto": tokens, "status_alinhamento": word["status"],
                          "inicio_segundos": word["inicio_segundos"], "fim_segundos": word["fim_segundos"]})
        records.append({"trecho": clip, "origem": row["origem"], "status_transcricao": row["status_transcricao"],
                        "hipotese": row["principal"], "palavras": words})
    return {key: value.report(config) for key, value in scores.items()}, records, dict(no_tokens)


def run(alignment_dir, output, profile):
    from piper.phonemize_espeak import EspeakPhonemizer

    config = profile["fonetica"]
    phonemizer = EspeakPhonemizer()

    @cache
    def phonemize(word):
        return ipa_tokens(phonemizer.phonemize(config["voz"], word))

    subsets, records, unmapped = analyze(read_source(alignment_dir), phonemize, config)
    summary = {"trechos": len(records), "unidades_inventario": len(INVENTORY),
               "subconjuntos": {key: value["distribuicao"] for key, value in subsets.items()}}
    report = {"versao_contrato": VERSION, "tipo": "cobertura-fonetica-voz", "resumo": summary,
              "configuracao": config, "metodo": "G2P eSpeak pt-br por palavra isolada, sem inferir pronúncia acústica.",
              "normalizacao_ipa": FOLD, "palavras_sem_ipa": unmapped, "subconjuntos": subsets, "trechos": records}
    (output / "cobertura-fonetica.json").write_text(json.dumps(report, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                                  encoding="utf-8")
    with (output / "cobertura-fonetica.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("subconjunto", "ipa", "grupo", "status", "ocorrencias", "gravacoes", "trechos",
                         "palavras_distintas", "exemplos"))
        for key, subset in subsets.items():
            for phone, result in subset["inventario"].items():
                writer.writerow((key, phone, *(result[field] for field in ("grupo", "status", "ocorrencias",
                                "gravacoes", "trechos", "palavras_distintas")), ", ".join(result["exemplos"])))
    return summary
