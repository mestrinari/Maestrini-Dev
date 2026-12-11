"""Normalização comparativa, classificação e métricas entre transcrições."""

from collections import Counter
from difflib import SequenceMatcher
import re
import unicodedata


UNITS = ("zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove",
         "dez", "onze", "doze", "treze", "catorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove")
TENS = ("", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa")
HUNDREDS = ("", "cento", "duzentos", "trezentos", "quatrocentos", "quinhentos",
            "seiscentos", "setecentos", "oitocentos", "novecentos")
ORTHOGRAPHY = {("pen", "drive"): ("pendrive",), ("quatorze",): ("catorze",)}
CONTRACTIONS = ({"para", "pra"}, {"para o", "pro"}, {"para a", "pra"}, {"está", "tá"},
                {"estou", "tô"}, {"estava", "tava"})
INTERJECTIONS = {"ei", "eh", "é", "ah", "hã", "hum", "opa", "ô", "oh", "ahã"}
FORMATTING = {"capitalizacao", "normalizacao_numerica", "ortografia_equivalente", "espacamento"}


def cardinal(number):
    if number < 20:
        return UNITS[number]
    if number < 100:
        head, rest = divmod(number, 10)
        return TENS[head] + (" e " + UNITS[rest] if rest else "")
    if number == 100:
        return "cem"
    head, rest = divmod(number, 100)
    return HUNDREDS[head] + (" e " + cardinal(rest) if rest else "")


def word_tokens(text):
    return re.findall(r"[^\W_]+", unicodedata.normalize("NFC", text.casefold()))


def expand_numbers(text):
    # Decimais, agrupamentos e códigos com zero inicial ficam para revisão.
    return re.sub(r"(?<![\w.,])(?:0|[1-9][0-9]{0,2})(?!\w|[.,][0-9])",
                  lambda match: cardinal(int(match[0])), text)


def normalize(text):
    words = word_tokens(expand_numbers(text))
    normalized = []
    index = 0
    while index < len(words):
        pair = tuple(words[index:index + 2])
        single = (words[index],)
        if pair in ORTHOGRAPHY:
            normalized.extend(ORTHOGRAPHY[pair])
            index += 2
        else:
            normalized.extend(ORTHOGRAPHY.get(single, single))
            index += 1
    return " ".join(normalized)


def edit_counts(reference, hypothesis):
    """Distância mínima com contagem determinística de S/D/I."""
    row = [(0, 0, j) for j in range(len(hypothesis) + 1)]
    for i, expected in enumerate(reference, 1):
        current = [(0, i, 0)]
        for j, actual in enumerate(hypothesis, 1):
            if expected == actual:
                current.append(row[j - 1])
                continue
            s, d, a = row[j - 1]
            substitution = (s + 1, d, a)
            s, d, a = row[j]
            deletion = (s, d + 1, a)
            s, d, a = current[-1]
            insertion = (s, d, a + 1)
            current.append(min((substitution, deletion, insertion), key=sum))
        row = current
    return row[-1]


def metrics(reference, hypothesis):
    left, right = reference.split(), hypothesis.split()
    s, d, i = edit_counts(left, right)
    errors = s + d + i
    return {"palavras_referencia": len(left), "caracteres_referencia": len(reference),
            "substituicoes": s, "remocoes": d, "insercoes": i,
            "wer": errors / len(left) if left else None,
            "cer": sum(edit_counts(reference, hypothesis)) / len(reference) if reference else None,
            "mer": errors / (len(left) + i) if left or i else None}


def lexical_differences(left, right):
    expected, actual = left.split(), right.split()
    differences = []
    for tag, a, b, c, d in SequenceMatcher(None, expected, actual, autojunk=False).get_opcodes():
        if tag == "equal":
            continue
        before, after = " ".join(expected[a:b]), " ".join(actual[c:d])
        pair = {before, after}
        if pair in CONTRACTIONS:
            category = "contracao"
        elif pair == {"porque", "por que"}:
            category = "grafia_contextual"
        elif (before or after) and (not before or before in INTERJECTIONS) and (not after or after in INTERJECTIONS):
            category = "interjeicao"
        else:
            category = {"delete": "omissao_lexical", "insert": "palavra_adicionada",
                        "replace": "substituicao_lexical"}[tag]
        differences.append({"categoria": category, "referencia": before, "hipotese": after,
                            "posicao_referencia": [a, b], "posicao_hipotese": [c, d]})
        if tag in ("delete", "insert") and b == len(expected) and d == len(actual):
            differences.append({"categoria": "continuacao_divergente",
                                "referencia": before, "hipotese": after})
    return differences


def punctuation_positions(text):
    expanded = expand_numbers(unicodedata.normalize("NFC", text.casefold()))
    expanded = re.sub(r"\bpen\s+drive\b", "pendrive", expanded)
    position = 0
    marks = []
    for token in re.findall(r"[^\W_]+|[^\w\s]", expanded):
        if token[0].isalnum():
            position += 1
        else:
            marks.append((position, token))
    return marks


def formatting_differences(a, b):
    categories = []
    if punctuation_positions(a) != punctuation_positions(b):
        categories.append("pontuacao")
    if word_tokens(a) != word_tokens(b):
        if word_tokens(expand_numbers(a)) != word_tokens(a) or word_tokens(expand_numbers(b)) != word_tokens(b):
            categories.append("normalizacao_numerica")
        if word_tokens(expand_numbers(a)) != word_tokens(expand_numbers(b)):
            categories.append("ortografia_equivalente")
    raw_a = re.findall(r"[^\W_]+", a)
    raw_b = re.findall(r"[^\W_]+", b)
    if raw_a != raw_b and [w.casefold() for w in raw_a] == [w.casefold() for w in raw_b]:
        categories.append("capitalizacao")
    if not categories and a != b and unicodedata.normalize("NFC", a) != unicodedata.normalize("NFC", b):
        categories.append("espacamento")
    return [{"categoria": category} for category in categories]


def compare(reference, hypothesis):
    left, right = normalize(reference), normalize(hypothesis)
    differences = lexical_differences(left, right) if left != right else formatting_differences(reference, hypothesis)
    return {"normalized_text": {"referencia": left, "hipotese": right},
            "metricas": metrics(left, right), "divergencias": differences,
            "categorias": dict(Counter(item["categoria"] for item in differences))}


def consensus(a, b, script_matched, no_speech_threshold):
    comparison = compare(a["text"], b["text"])
    categories = comparison["categorias"].keys()
    weak = any(p["segments"] and all(segment["no_speech_prob"] is not None
                                     and segment["no_speech_prob"] >= no_speech_threshold
                                     for segment in p["segments"]) for p in (a, b))
    reasons = sorted(categories - FORMATTING)
    if not comparison["normalized_text"]["referencia"] or not comparison["normalized_text"]["hipotese"]:
        reasons.append("passe_sem_texto")
    if weak:
        reasons.append("possivel_texto_sem_evidencia_acustica")
    if script_matched is False:
        reasons.append("divergencia_no_roteiro_da_gravacao")
    if script_matched is None:
        reasons.append("roteiro_indisponivel")
    return {**comparison, "motivos_revisao": reasons, "status": "revisao" if reasons else "consenso_textual",
            "training_text": None if reasons else " ".join(expand_numbers(a["text"]).split())}
