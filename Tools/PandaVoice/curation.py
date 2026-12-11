"""Fila de escuta, decisões auditáveis e reavaliação da qualidade."""

from collections import Counter
import csv
import json
import os
from pathlib import Path
import re
from urllib.parse import quote

from consensus import expand_numbers, normalize
from contracts import VERSION, fields, read_json, require, sha256
from quality_gate import STAGES, STATES, audio_error, decide, load_evidence, unique_index


ACTIONS = {"confirmar", "corrigir", "manter_revisao", "rejeitar"}
RESOLVABLE = {"alertas_acusticos_da_origem", "duracao_fora_da_faixa_preferencial", "leitura_ctc_divergente",
              "identidade_vocal_sem_apoio", "outlier_prosodico", "emocao_incerta", "fonemas_pouco_representados"}
DECISION_FIELDS = dict.fromkeys(("trecho", "sha256_wav", "acao", "revisor", "escuta_confirmada",
                               "texto", "notas", "motivos_resolvidos"))


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, allow_nan=False, indent=2) + "\n", encoding="utf-8")


def load_gate(folder):
    report_path = folder / "quality-gate.json"
    execution = read_json(folder / "execucao.json")
    require(execution.get("versao_contrato") == VERSION and execution.get("tipo") == "execucao-voz"
            and execution.get("etapa") == "avaliar-qualidade" and execution.get("status") == "concluida"
            and execution.get("artefatos", {}).get(report_path.name) == sha256(report_path), "Quality Gate íntegro")
    report = read_json(report_path)
    require(report.get("versao_contrato") == VERSION and report.get("tipo") == "quality-gate-voz",
            "contrato Quality Gate")
    folders = {}
    for key, (_, filename, _) in STAGES.items():
        identities = execution["entradas"][key]
        folder = Path(identities[filename]["caminho"]).parent
        for artifact in ("execucao.json", filename):
            require(sha256(folder / artifact) == identities[artifact]["sha256"], f"entrada original {key}/{artifact}")
        folders[key] = folder
    return report, folders, sha256(report_path)


def read_review(path, gate_hash, clips):
    if path is None:
        return {}
    data = read_json(path)
    fields(data, dict.fromkeys(("tipo", "versao_contrato", "quality_gate_sha256", "decisoes")), "curadoria")
    require(type(data["versao_contrato"]) is int and data["versao_contrato"] == VERSION
            and data["tipo"] == "decisoes-curadoria-voz" and data["quality_gate_sha256"] == gate_hash
            and isinstance(data["decisoes"], list), "curadoria corresponde ao Quality Gate")
    decisions = {}
    for row in data["decisoes"]:
        fields(row, DECISION_FIELDS, "decisão de curadoria")
        name = row["trecho"]
        require(isinstance(name, str) and name in clips and name not in decisions
                and clips[name]["status"] == "revisao" and row["sha256_wav"] == clips[name]["sha256_wav"],
                "trecho de curadoria válido e único")
        require(isinstance(row["acao"], str) and row["acao"] in ACTIONS and row["escuta_confirmada"] is True
                and isinstance(row["revisor"], str) and 1 <= len(row["revisor"].strip()) <= 150
                and isinstance(row["notas"], str) and 1 <= len(row["notas"].strip()) <= 2000,
                f"escuta, revisor, ação e justificativa para {name}")
        codes = row["motivos_resolvidos"]
        proposed = {finding["codigo"] for finding in clips[name]["motivos"] if finding["nivel"] == "revisao"}
        require(isinstance(codes, list) and all(isinstance(code, str) and code in RESOLVABLE & proposed for code in codes)
                and len(set(codes)) == len(codes), f"motivos resolvidos de {name}")
        if row["acao"] in {"confirmar", "corrigir"}:
            text = row["texto"]
            require(isinstance(text, str) and len(text) <= 2000 and not any(c in text for c in "|\r\n")
                    and normalize(text), f"texto revisado de {name}")
        else:
            require(row["texto"] is None and not codes, f"ação sem edição de {name}")
        decisions[name] = row
    return decisions


def disposition(original, decision, evaluated):
    """Aplica somente resoluções humanas permitidas e preserva rejeições objetivas."""
    if decision is None:
        return {key: evaluated[key] for key in ("status", "motivos", "texto_treino")}
    action = decision["acao"]
    if action in {"manter_revisao", "rejeitar"}:
        reject = action == "rejeitar"
        findings = [*evaluated["motivos"], {"nivel": "rejeicao" if reject else "revisao",
                    "codigo": "rejeicao_na_escuta" if reject else "pendencia_na_escuta", "evidencia": decision["notas"]}]
        return {"status": "rejeitado" if reject or evaluated["status"] == "rejeitado" else "revisao",
                "motivos": findings, "texto_treino": None}
    resolved = set(decision["motivos_resolvidos"])
    findings = [reason for reason in evaluated["motivos"]
                if reason["nivel"] == "rejeicao" or reason["codigo"] not in RESOLVABLE & resolved]
    status = ("rejeitado" if any(reason["nivel"] == "rejeicao" for reason in findings)
              else "revisao" if findings else "aprovado")
    return {"status": status, "motivos": findings, "texto_treino": decision["texto"].strip() if status == "aprovado" else None}


def preview_text(raw):
    spaced = " ".join(expand_numbers(raw).split())
    return re.sub(r"\bpen drive\b", "pendrive", spaced)


def queue(gate, output):
    from alignment import read_transcription

    gate_rows, folders, digest = load_gate(gate)
    _, transcript, raw = read_transcription(folders["transcricao"])
    indexed = unique_index(transcript["trechos"], "trecho", "transcrição")
    clips = []
    segmentation = read_json(folders["segmentacao"] / "execucao.json")["artefatos"]
    for row in gate_rows["trechos"]:
        if row["status"] != "revisao":
            continue
        name = row["trecho"]
        require(not audio_error(folders["segmentacao"], name, row["sha256_wav"], segmentation.get(name)), name)
        relative = Path(os.path.relpath(folders["segmentacao"] / name, start=output)).as_posix()
        a, b = (raw[name, label] for label in ("a", "b"))
        clips.append({"trecho": name, "origem": row["origem"], "sha256_wav": row["sha256_wav"],
                      "duracao_segundos": row["duracao_segundos"], "audio": quote(relative, safe="/"),
                      "asr_a": a, "asr_b": b, "roteiro": indexed[name]["source_script"],
                      "rascunho": preview_text(indexed[name]["training_text"] or a),
                      "motivos": row["motivos"],
                      "resolucoes_permitidas": [item["codigo"] for item in row["motivos"]
                                                if item["nivel"] == "revisao" and item["codigo"] in RESOLVABLE]})
    data = {"versao_contrato": VERSION, "tipo": "fila-curadoria-voz", "quality_gate_sha256": digest, "trechos": clips}
    write_json(output / "fila-curadoria.json", data)
    write_json(output / "decisoes-vazias.json", {"versao_contrato": VERSION, "tipo": "decisoes-curadoria-voz",
                                               "quality_gate_sha256": digest, "decisoes": []})
    template = Path(__file__).with_name("curadoria.html").read_text(encoding="utf-8")
    embedded = json.dumps(data, ensure_ascii=False).replace("<", "\\u003c")
    (output / "escuta.html").write_text(template.replace("__FILA_CURADORIA__", embedded), encoding="utf-8")
    return {"trechos_na_fila": len(clips)}


def reevaluate(gate, decision_path, output):
    baseline, folders, digest = load_gate(gate)
    available = unique_index(baseline["trechos"], "trecho", "decisão original")
    reviews = read_review(decision_path, digest, available)
    reports, hashes = load_evidence(folders)
    inspection = unique_index(reports["inspecao"]["originais"], "arquivo", "inspeção")
    evidence = {kind: unique_index(reports[kind]["trechos"], "trecho", kind)
                for kind in ("transcricao", "alinhamento", "prosodia", "emocao")}
    aligner = None
    rows = []
    for name, original in available.items():
        decision = reviews.get(name)
        integrity = audio_error(folders["segmentacao"], name, original["sha256_wav"], hashes.get(name))
        row = {"trecho": name, "origem": original["origem"], "sha256_wav": original["sha256_wav"],
               "duracao_segundos": original["duracao_segundos"], "status_anterior": original["status"],
               "curadoria": decision, "novo_alinhamento": None}
        rows.append(row)
        if integrity:
            row.update(status="rejeitado", texto_treino=None, motivos=[*original["motivos"],
                       {"nivel": "rejeicao", "codigo": integrity, "evidencia": None}])
            continue
        aligned = evidence["alinhamento"][name]
        hypothesis = aligned["hipoteses"][aligned["principal"]]
        transcript = evidence["transcricao"][name]
        rare = original["fonemas_pouco_representados"]
        if decision and decision["acao"] in {"confirmar", "corrigir"}:
            text = decision["texto"].strip()
            normalized = normalize(text)
            prior = normalize(hypothesis["texto"])
            require(decision["acao"] != "confirmar" or normalized == prior, f"use corrigir para mudança lexical em {name}")
            if normalized != prior:
                from alignment import Wav2VecCTC, align_text
                from scipy.io import wavfile

                if aligner is None:
                    run = read_json(folders["alinhamento"] / "execucao.json")
                    checkpoint = run["entradas"]["modelo_ctc"]
                    for item in checkpoint.values():
                        require(sha256(Path(item["caminho"])) == item["sha256"], "modelo CTC original íntegro")
                    settings = run["configuracao_efetiva"]["alinhamento"]
                    aligner = Wav2VecCTC(Path(checkpoint["model.safetensors"]["caminho"]).parent, settings)
                rate, samples = wavfile.read(folders["segmentacao"] / name)
                hypothesis = align_text(aligner.emissions(samples, rate), text, aligner.vocabulary, aligner.blank,
                                        aligner.stride, aligner.offset, len(samples) / rate, settings)
                row["novo_alinhamento"] = hypothesis
                if baseline["configuracao"]["revisar_fonemas_pouco_representados"]:
                    rare = revised_rare(hypothesis, reports["fonetica"])
            transcript = {"status": "consenso_textual", "training_text": text, "motivos_revisao": [],
                          "normalized_text": {"curadoria": normalized}}
        evaluated = decide(baseline["configuracao"], original["duracao_segundos"], None,
                           inspection[original["origem"]], transcript, hypothesis,
                           evidence["prosodia"][name], evidence["emocao"][name], rare)
        row.update(disposition(original, decision, evaluated))
    grouped = Counter(row["status"] for row in rows)
    summary = {"trechos": len(rows), "decisoes_de_escuta": len(reviews), "pendentes_de_escuta": sum(
        row["curadoria"] is None and row["status_anterior"] == "revisao" for row in rows),
        "realinhados": sum(row["novo_alinhamento"] is not None for row in rows),
        "status": {state: grouped[state] for state in STATES}}
    write_json(output / "curadoria.json", {"versao_contrato": VERSION, "tipo": "curadoria-voz",
               "quality_gate_sha256": digest, "configuracao": baseline["configuracao"], "resumo": summary, "trechos": rows})
    with (output / "curadoria.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.writer(file, delimiter=";")
        writer.writerow(("trecho", "origem", "status_anterior", "status", "acao_de_escuta", "motivos"))
        for row in rows:
            writer.writerow((*(row[key] for key in ("trecho", "origem", "status_anterior", "status")),
                             row["curadoria"]["acao"] if row["curadoria"] else "pendente",
                             ", ".join(item["codigo"] for item in row["motivos"])))
    return summary


def revised_rare(hypothesis, report):
    from piper.phonemize_espeak import EspeakPhonemizer
    from phonetics import FOLD, ipa_tokens

    ph = EspeakPhonemizer()
    inventory = report["subconjuntos"]["consenso_alinhado"]["inventario"]
    observed = {FOLD.get(phone, phone) for row in hypothesis["palavras"] if row["status"] == "alinhado"
                for phone in ipa_tokens(ph.phonemize("pt-br", row["palavra"]))}
    return sorted(phone for phone in observed if phone in inventory and inventory[phone]["status"] != "representado")
