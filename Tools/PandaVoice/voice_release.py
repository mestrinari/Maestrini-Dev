"""Publicação atômica de um candidato versionado com aprovação explícita."""

import errno
import math
import os
from pathlib import Path
import re
import shutil
from tempfile import TemporaryDirectory

from contracts import VERSION, fields, numeric, read_json, require, sha256
from curation import write_json
from dataset_builder import stable_hash


APP_DIRECTORY = Path("/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Piper/Brasil")
MODEL_VERSION = re.compile(r"panda-voz-[0-9a-f]{64}")
RELEASE_PREFIX = "pt_BR-panda-v-"
FILES = ("benchmark.json", "modelo/manifesto-modelo.json", "modelo/panda-candidato.onnx",
         "modelo/panda-candidato.onnx.json")
APPROVAL_KEYS = dict.fromkeys(("tipo", "versao_contrato", "decisao", "versao_modelo",
                              "benchmark_sha256", "responsavel", "justificativa"))


def read_benchmark(folder):
    run = read_json(folder / "execucao.json")
    report = folder / FILES[0]
    digest = sha256(report)
    require(type(run.get("versao_contrato")) is int and run["versao_contrato"] == VERSION
            and run.get("tipo") == "execucao-voz" and run.get("etapa") == "treinar-benchmark"
            and run.get("status") == "concluida" and run.get("artefatos", {}).get(FILES[0]) == digest,
            "execução de benchmark íntegra")
    benchmark = read_json(report)
    require(benchmark.get("versao_contrato") == VERSION and benchmark.get("tipo") == "benchmark-voz",
            "contrato do benchmark")
    return run, benchmark, digest


def candidate(folder, run, benchmark):
    require(benchmark.get("status") == "concluido" and benchmark.get("treino_executado") is True
            and type(benchmark.get("trechos_testados")) is int and benchmark["trechos_testados"] > 0
            and len(benchmark.get("trechos", [])) == benchmark["trechos_testados"]
            and set(benchmark.get("metricas", {})) == {"v1", "v2", "candidato"}
            and all(numeric(row.get(metric), 0, float("inf")) and math.isfinite(row[metric])
                    for row in benchmark["metricas"].values()
                    for metric in ("wer", "cer", "rtf_mediano")), "benchmark comparativo concluído")
    for filename in FILES[1:]:
        require((folder / filename).is_file() and sha256(folder / filename) == run["artefatos"].get(filename),
                f"artefato íntegro: {filename}")
    model = read_json(folder / FILES[1])
    version = model.get("versao_modelo")
    require(isinstance(version, str) and MODEL_VERSION.fullmatch(version) and version == benchmark.get("versao_modelo")
            and version == "panda-voz-" + stable_hash({key: value for key, value in model.items() if key != "versao_modelo"})
            and model.get("receita", {}).get("dataset") == benchmark.get("dataset")
            and model["onnx_sha256"] == run["artefatos"][FILES[2]]
            and model["config_sha256"] == run["artefatos"][FILES[3]], "identidade e origem do candidato")
    config = read_json(folder / FILES[3])
    require(config.get("espeak", {}).get("voice") == "pt-br" and config.get("num_speakers") == 1
            and numeric(config.get("audio", {}).get("sample_rate"), 16000, 48000, True),
            "configuração Piper pt-BR mono-locutor")
    return model


def read_approval(path, model_version, benchmark_sha):
    approval = read_json(path)
    fields(approval, APPROVAL_KEYS, "aprovação do candidato")
    require(type(approval["versao_contrato"]) is int and approval["versao_contrato"] == VERSION
            and approval["tipo"] == "aprovacao-modelo-voz"
            and approval["decisao"] in ("aprovado", "rejeitado")
            and approval["versao_modelo"] == model_version and approval["benchmark_sha256"] == benchmark_sha
            and all(isinstance(approval[key], str) and 0 < len(approval[key].strip()) <= limit
                    for key, limit in (("responsavel", 150), ("justificativa", 2000))),
            "aprovação vinculada à versão e ao benchmark")
    return approval


def installed_matches(path, receipt):
    return (not path.is_symlink() and read_json(path / "publicacao.json") == receipt
            and sha256(path / "voice.onnx") == receipt["modelSha256"]
            and sha256(path / "voice.onnx.json") == receipt["configSha256"])


def install(folder, destination, receipt):
    final = destination / receipt["modelId"]
    destination.mkdir(parents=True, exist_ok=True)
    if final.exists() or final.is_symlink():
        require(installed_matches(final, receipt), "versão já ocupada por uma publicação diferente")
        return "ja_publicado"
    with TemporaryDirectory(prefix=".publicacao-", dir=destination) as temporary:
        payload = Path(temporary) / "voz"
        payload.mkdir()
        for source, target, expected in ((FILES[2], "voice.onnx", "modelSha256"),
                                         (FILES[3], "voice.onnx.json", "configSha256")):
            shutil.copyfile(folder / source, payload / target)
            require(sha256(payload / target) == receipt[expected], f"cópia íntegra de {target}")
        write_json(payload / "publicacao.json", receipt)
        try:
            os.rename(payload, final)
        except OSError as error:
            if error.errno not in (errno.ENOTEMPTY, errno.EEXIST):
                raise
            require(installed_matches(final, receipt), "publicação concorrente incompatível")
            return "ja_publicado"
    return "publicado"


def run(folder, approval_path, destination, output):
    execution, benchmark, digest = read_benchmark(folder)
    report = {"tipo": "publicacao-modelo-voz", "versao_contrato": VERSION, "benchmark_sha256": digest,
              "status": "bloqueado", "versao_modelo": benchmark.get("versao_modelo")}
    if benchmark.get("status") == "bloqueado":
        report["motivo"] = benchmark.get("motivo", "benchmark_bloqueado")
    elif approval_path is None:
        report["motivo"] = "sem_aprovacao"
    else:
        model = candidate(folder, execution, benchmark)
        approval_digest = sha256(approval_path)
        approval = read_approval(approval_path, model["versao_modelo"], digest)
        require(sha256(approval_path) == approval_digest, "aprovação estável")
        if approval["decisao"] == "rejeitado":
            report["motivo"] = "candidato_rejeitado"
        else:
            identifier = RELEASE_PREFIX + model["versao_modelo"].removeprefix("panda-voz-")[:16]
            receipt = {"schemaVersion": VERSION, "modelId": identifier, "modelVersion": model["versao_modelo"],
                       "status": "aprovado", "modelSha256": model["onnx_sha256"], "configSha256": model["config_sha256"],
                       "benchmarkSha256": digest, "approvalSha256": approval_digest}
            app = destination if destination is not None else APP_DIRECTORY
            require(app.is_absolute() and app.name == "Brasil", "diretório absoluto da região Brasil")
            result = install(folder, app / "versoes", receipt)
            report.update(status=result, id_app=identifier, destino=str(app / "versoes" / identifier),
                          aprovacao_sha256=approval_digest)
    write_json(output / "publicacao.json", report)
    return report
