"""Decisões reproduzíveis sobre integridade e evidência por trecho."""

from collections import Counter
import csv
import json
import math
from pathlib import Path

from contracts import VERSION, numeric, read_json, require, sha256


STAGES = {
    "inspecao": ("inspecionar", "qualidade.json", "inspecao-acustica-voz"),
    "segmentacao": ("segmentar", "segmentacao.json", "segmentacao-voz"),
    "transcricao": ("transcrever", "transcricao.json", "consenso-transcricao-voz"),
    "alinhamento": ("alinhar", "alinhamento.json", "alinhamento-forcado-voz"),
    "prosodia": ("analisar-prosodia", "prosodia.json", "prosodia-identidade-voz"),
    "emocao": ("classificar-emocao", "emocao.json", "classificacao-emocional-voz"),
    "fonetica": ("medir-fonetica", "cobertura-fonetica.json", "cobertura-fonetica-voz"),
}
LINKS = (
    ("segmentacao", "inspecao", ("inspecao",)),
    ("transcricao", "segmentacao", ("segmentacao",)),
    ("alinhamento", "segmentacao", ("segmentacao",)),
    ("alinhamento", "transcricao", ("transcricao", "transcricao.json")),
    ("prosodia", "segmentacao", ("segmentacao",)),
    ("prosodia", "alinhamento", ("alinhamento",)),
    ("emocao", "segmentacao", ("segmentacao",)),
    ("emocao", "prosodia", ("prosodia",)),
    ("fonetica", "alinhamento", ("alinhamento",)),
)
STATES = ("aprovado", "revisao", "rejeitado")


def load_evidence(directories):
    reports, runs, digests = {}, {}, {}
    for key, (stage, filename, kind) in STAGES.items():
        base = directories[key]
        execution = read_json(base / "execucao.json")
        path = base / filename
        digest = sha256(path)
        require(type(execution.get("versao_contrato")) is int and execution["versao_contrato"] == VERSION
                and execution.get("tipo") == "execucao-voz" and execution.get("etapa") == stage
                and execution.get("status") == "concluida" and execution.get("artefatos", {}).get(filename) == digest,
                f"execução íntegra de {stage}")
        report = read_json(path)
        require(type(report.get("versao_contrato")) is int and report["versao_contrato"] == VERSION
                and report.get("tipo") == kind, f"contrato de {stage}")
        reports[key], runs[key], digests[key] = report, execution, digest
    for derived, parent, keys in LINKS:
        entry = runs[derived].get("entradas", {})
        for key in keys:
            entry = entry.get(key, {})
        require(entry.get("sha256") == digests[parent], f"vínculo {derived} → {parent}")
    return reports, runs["segmentacao"]["artefatos"]


def unique_index(rows, key, label):
    result = {row[key]: row for row in rows}
    require(len(result) == len(rows), f"{label} duplicado")
    return result


def audio_error(folder, name, expected, registered):
    relative = Path(name)
    if len(relative.parts) != 2 or relative.parts[0] != "wavs" or relative.suffix != ".wav":
        return "caminho_audio_invalido"
    candidate = folder / relative
    if not candidate.resolve().is_relative_to(folder.resolve()):
        return "caminho_audio_invalido"
    if not candidate.is_file():
        return "audio_ausente"
    if not expected or expected != registered or sha256(candidate) != expected:
        return "hash_audio_divergente"
    return None


def word_coverage(hypothesis, duration):
    rows = hypothesis["palavras"]
    last = 0
    accepted = 0
    for word in rows:
        start, end = word["inicio_segundos"], word["fim_segundos"]
        if word["status"] == "alinhado":
            if not (isinstance(start, (int, float)) and isinstance(end, (int, float))
                    and 0 <= last <= start < end <= duration):
                return None
            last = end
            accepted += 1
        elif word["status"] != "sem_alinhamento" or start is not None or end is not None:
            return None
    return accepted / len(rows) if rows else 0


def decide(config, duration, integrity, inspection, transcript, alignment, prosody, emotion, rare):
    findings = []

    def reject(code, evidence=None):
        findings.append({"nivel": "rejeicao", "codigo": code, "evidencia": evidence})

    def review(code, evidence=None):
        findings.append({"nivel": "revisao", "codigo": code, "evidencia": evidence})

    coverage = word_coverage(alignment, duration)
    confidence = alignment["confidence"]
    similarity = prosody["identidade"]["similaridade_cosseno"]
    confidence = confidence if numeric(confidence, 0, 1) else None
    similarity = similarity if numeric(similarity, -1, 1) else None
    if integrity:
        reject(integrity)
    if inspection["status"] == "bloqueado":
        reject("origem_bloqueada_na_inspecao", inspection["bloqueios"])
    elif config["revisar_alertas_acusticos"] and inspection["status"] == "revisao":
        review("alertas_acusticos_da_origem", inspection["alertas"])
    if not math.isfinite(duration) or duration <= 0:
        reject("duracao_invalida")
    elif not config["duracao_minima_revisao_segundos"] <= duration <= config["duracao_maxima_revisao_segundos"]:
        review("duracao_fora_da_faixa_preferencial", duration)
    if not any(transcript["normalized_text"].values()):
        reject("transcricao_sem_texto")
    elif transcript["status"] != "consenso_textual" or not transcript["training_text"]:
        review("transcricao_pendente", transcript["motivos_revisao"])
    if coverage is None:
        reject("limites_de_palavra_invalidos")
    elif coverage < config["cobertura_alinhamento_rejeicao"] or alignment["status"] == "sem_alinhamento":
        reject("alinhamento_insuficiente", coverage)
    elif coverage < config["cobertura_alinhamento_aprovacao"]:
        review("cobertura_lexical_baixa", coverage)
    if confidence is None or confidence < config["confianca_alinhamento_aprovacao"]:
        review("confianca_alinhamento_baixa", confidence)
    # CTC livre divergente e palavras forçadas sem apoio são evidências separadas.
    if config["revisar_divergencias_ctc"] and alignment["palavras_sem_alinhamento"]:
        review("palavras_sem_alinhamento", alignment["palavras_sem_alinhamento"])
    if config["revisar_divergencias_ctc"] and alignment["ctc_sem_correspondencia"]:
        review("leitura_ctc_divergente", [item["palavra_ctc"] for item in alignment["ctc_sem_correspondencia"]])
    if similarity is None or similarity < config["similaridade_vocal_minima"]:
        review("identidade_vocal_sem_apoio", similarity)
    if config["revisar_outliers_prosodicos"] and prosody["alertas"]:
        review("outlier_prosodico", prosody["alertas"])
    if config["revisar_emocao_incerta"] and emotion["status"] == "revisao":
        review("emocao_incerta", emotion["motivos_revisao"])
    if config["revisar_fonemas_pouco_representados"] and rare:
        review("fonemas_pouco_representados", rare)
    status = "rejeitado" if any(finding["nivel"] == "rejeicao" for finding in findings) else "revisao" if findings else "aprovado"
    return {"status": status, "motivos": findings, "cobertura_alinhamento": coverage,
            "confianca_alinhamento": confidence, "similaridade_vocal": similarity,
            "texto_treino": transcript["training_text"] if status == "aprovado" else None}


def run(directories, output, profile):
    from phonetics import FOLD

    reports, hashes = load_evidence(directories)
    config = profile["quality_gate"]
    origins = reports["segmentacao"]["originais"]
    pieces = [(source, piece) for source in origins for piece in source["trechos"]]
    piece_ids = {piece["arquivo"] for _, piece in pieces}
    require(len(piece_ids) == len(pieces), "trechos de segmentação duplicados")
    acoustic = unique_index(reports["inspecao"]["originais"], "arquivo", "original da inspeção")
    require(len(origins) == len(acoustic) and {source["arquivo"] for source in origins} == acoustic.keys(),
            "cobertura da inspeção")
    evidence = {}
    for kind in ("transcricao", "alinhamento", "prosodia", "emocao", "fonetica"):
        evidence[kind] = unique_index(reports[kind]["trechos"], "trecho", kind)
        require(evidence[kind].keys() == piece_ids, f"cobertura de {kind}")
    rare_units = reports["fonetica"]["subconjuntos"]["consenso_alinhado"]["inventario"]
    decisions = []
    for source, piece in pieces:
        name, origin = piece["arquivo"], source["arquivo"]
        scan = acoustic[origin]
        require(scan["sha256_esperado"] == source["sha256_origem"], f"hash do original {origin}")
        transcript, aligned, prosody, emotion, phonetics = (evidence[kind][name] for kind in evidence)
        require(all(item["origem"] == origin for item in (transcript, aligned, prosody, emotion, phonetics)),
                f"origem das evidências de {name}")
        duration = (piece["fim_amostra"] - piece["inicio_amostra"]) / source["taxa_hz"]
        require(all(math.isclose(item["duracao_segundos"], duration, abs_tol=1e-8) for item in (aligned, prosody, emotion)),
                f"duração das evidências de {name}")
        require(aligned["status_transcricao"] == phonetics["status_transcricao"] == transcript["status"]
                and aligned["principal"] == phonetics["hipotese"], f"hipótese textual de {name}")
        present = {FOLD.get(phone, phone) for word in phonetics["palavras"] if word["status_alinhamento"] == "alinhado"
                   for phone in word["ipa_previsto"]}
        rare = sorted(phone for phone in present if phone in rare_units and rare_units[phone]["status"] != "representado")
        integrity = audio_error(directories["segmentacao"], name, piece["sha256"], hashes.get(name))
        result = decide(config, duration, integrity, scan, transcript, aligned["hipoteses"][aligned["principal"]],
                        prosody, emotion, rare)
        decisions.append({"trecho": name, "origem": origin, "sha256_wav": piece["sha256"],
                          "inicio_amostra": piece["inicio_amostra"], "fim_amostra": piece["fim_amostra"],
                          "duracao_segundos": duration, "status_transcricao": transcript["status"],
                          "status_emocao": emotion["status"], "fonemas_pouco_representados": rare, **result})
    counts = Counter(row["status"] for row in decisions)
    exclusions = [{"origem": source["arquivo"], "status": source["status"], "motivo": source.get("motivo")}
                  for source in origins if not source["trechos"]]
    summary = {"trechos": len(decisions), "status": {state: counts[state] for state in STATES},
               "duracao_segundos": {state: sum(row["duracao_segundos"] for row in decisions if row["status"] == state)
                                    for state in STATES},
               "motivos": dict(Counter(item["codigo"] for row in decisions for item in row["motivos"])),
               "originais_sem_trechos": len(exclusions)}
    report = {"tipo": "quality-gate-voz", "versao_contrato": VERSION, "configuracao": config,
              "resumo": summary, "trechos": decisions, "originais_sem_trechos": exclusions}
    (output / "quality-gate.json").write_text(json.dumps(report, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
                                              encoding="utf-8")
    with (output / "quality-gate.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "origem", "status", "duracao_segundos", "cobertura_alinhamento",
                         "confianca_alinhamento", "similaridade_vocal", "motivos", "fonemas_pouco_representados"))
        for row in decisions:
            writer.writerow((*(row[key] for key in ("trecho", "origem", "status", "duracao_segundos",
                             "cobertura_alinhamento", "confianca_alinhamento", "similaridade_vocal")),
                             ", ".join(item["codigo"] for item in row["motivos"]),
                             ", ".join(row["fonemas_pouco_representados"])))
    return summary
