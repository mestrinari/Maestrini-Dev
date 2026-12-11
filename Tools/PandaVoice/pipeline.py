"""Pontos de entrada e registros de execução do pipeline offline."""

import argparse
from datetime import datetime, timezone
from importlib.metadata import PackageNotFoundError, version
import json
from pathlib import Path
import platform
import shutil
import sys
from uuid import uuid4

from contracts import DEFAULT_PROFILE, VERSION, load_profile, read_json, require, sha256
from quality_gate import STAGES as QUALITY_STAGES


PACKAGES = ("numpy", "scipy", "faster-whisper", "ctranslate2", "piper-tts", "torch", "lightning", "onnx",
            "transformers", "safetensors", "swift-f0", "sherpa-onnx")


def now():
    return datetime.now(timezone.utc).isoformat()


def runtime():
    packages = {}
    for package in PACKAGES:
        try:
            packages[package] = version(package)
        except PackageNotFoundError:
            continue
    return {"python": platform.python_version(), "plataforma": platform.platform(), "pacotes": packages}


def write_record(path, record):
    pending = path.with_suffix(".tmp")
    pending.write_text(json.dumps(record, indent=2, ensure_ascii=False, allow_nan=False) + "\n", encoding="utf-8")
    pending.replace(path)


def identity(path):
    return {"caminho": str(path.absolute()), "sha256": sha256(path)}


def asr_snapshot(path):
    require(all((path / name).is_file() for name in ("model.bin", "config.json", "tokenizer.json")),
            "snapshot local do faster-whisper")
    return {file.name: identity(file) for file in sorted(path.iterdir()) if file.is_file()}


def inputs(args):
    if args.etapa == "publicar-voz":
        evidence = {name: identity(args.benchmark / name) for name in ("execucao.json", "benchmark.json")}
        if args.aprovacao is not None:
            evidence["aprovacao"] = identity(args.aprovacao)
        return evidence
    if args.etapa == "treinar-benchmark":
        from voice_benchmark import baseline_snapshot, dataset_manifest
        manifest = dataset_manifest(args.dataset)
        result = {"dataset": identity(args.dataset / "manifest.json"),
                  "indice_baseline": identity(args.baseline / "SHA256SUMS")}
        if manifest["status"] == "pronto":
            require(all(getattr(args, key) is not None for key in
                        ("checkpoint_base", "modelo_asr", "python_asr", "python_piper")), "dependências do treino e teste")
            result.update(baseline=baseline_snapshot(args.baseline), checkpoint_base=identity(args.checkpoint_base),
                          modelo_asr=asr_snapshot(args.modelo_asr), python_asr=identity(args.python_asr),
                          python_piper=identity(args.python_piper))
        return result
    if args.etapa == "construir-dataset":
        return {"gate": {name: identity(args.gate / name) for name in ("quality-gate.json", "execucao.json")},
                "curadoria": {name: identity(args.curadoria / name) for name in ("curadoria.json", "execucao.json")}}
    if args.etapa in ("preparar-curadoria", "reavaliar-curadoria"):
        evidence = {name: identity(args.gate / name) for name in ("quality-gate.json", "execucao.json")}
        if args.etapa == "preparar-curadoria":
            evidence["interface"] = identity(Path(__file__).with_name("curadoria.html"))
        elif args.decisoes:
            evidence["decisoes"] = identity(args.decisoes)
        return evidence
    if args.etapa == "avaliar-qualidade":
        return {key: {name: identity(getattr(args, key) / name) for name in ("execucao.json", filename)}
                for key, (_, filename, _) in QUALITY_STAGES.items()}
    if args.etapa == "medir-fonetica":
        return {"alinhamento": identity(args.alinhamento / "alinhamento.json"),
                "execucao_alinhamento": identity(args.alinhamento / "execucao.json")}
    if args.etapa == "classificar-emocao":
        return {"segmentacao": identity(args.segmentacao / "segmentacao.json"),
                "execucao_segmentacao": identity(args.segmentacao / "execucao.json"),
                "prosodia": identity(args.prosodia / "prosodia.json"),
                "execucao_prosodia": identity(args.prosodia / "execucao.json"),
                "modelo_emocao": {name: identity(args.modelo_emocao / name)
                                  for name in ("config.json", "preprocessor_config.json", "model.safetensors")}}
    if args.etapa == "analisar-prosodia":
        return {"segmentacao": identity(args.segmentacao / "segmentacao.json"),
                "execucao_segmentacao": identity(args.segmentacao / "execucao.json"),
                "alinhamento": identity(args.alinhamento / "alinhamento.json"),
                "execucao_alinhamento": identity(args.alinhamento / "execucao.json"),
                "modelo_identidade": identity(args.modelo_identidade)}
    if args.etapa == "alinhar":
        return {"segmentacao": identity(args.segmentacao / "segmentacao.json"),
                "execucao_segmentacao": identity(args.segmentacao / "execucao.json"),
                "transcricao": {name: identity(args.transcricao / name)
                                for name in ("execucao.json", "transcricao.json", "asr-bruto.jsonl")},
                "modelo_ctc": {name: identity(args.modelo_ctc / name)
                               for name in ("config.json", "preprocessor_config.json", "vocab.json", "model.safetensors")}}
    if args.etapa == "transcrever":
        result = {"segmentacao": identity(args.segmentacao / "segmentacao.json"),
                "execucao_segmentacao": identity(args.segmentacao / "execucao.json"),
                "roteiros": identity(args.baseline / "corpus-asr/inputs.json"),
                "modelo_a": asr_snapshot(args.modelo_a), "modelo_b": asr_snapshot(args.modelo_b)}
        if args.retomar:
            result["retomada"] = {name: identity(args.retomar / name) for name in ("execucao.json", "asr-bruto.jsonl")}
        return result
    if args.etapa == "inspecionar":
        return {"inventario": identity(args.baseline / "inventario.json"),
                "referencia_asr": identity(args.baseline / "corpus-asr/inputs.json")}
    if args.etapa == "segmentar":
        return {"inventario": identity(args.baseline / "inventario.json"),
                "inspecao": identity(args.inspecao / "qualidade.json"),
                "execucao_inspecao": identity(args.inspecao / "execucao.json"),
                "modelo_asr": asr_snapshot(args.modelo_asr)}
    if args.etapa == "preparar":
        return {"manifesto_origem": identity(args.origem / "manifest.json"),
                "modelo_asr": {path.name: identity(path) for path in sorted(args.modelo_asr.iterdir())
                               if path.is_file()}}
    if args.etapa == "treinar":
        return {"manifesto_dataset": identity(args.dataset / "manifest.json"),
                "checkpoint_base": identity(args.checkpoint_base)}
    record_file = args.treino / "execucao.json"
    previous = read_json(record_file)
    require(type(previous.get("versao_contrato")) is int and previous["versao_contrato"] == VERSION
            and previous.get("tipo") == "execucao-voz"
            and previous.get("etapa") == "treinar" and previous.get("status") == "concluida", "execução de treino")
    artifacts = previous["artefatos"]
    local = {name: identity(args.treino / name) for name in ("treino/best.ckpt", "treino/voice.onnx.json")}
    require(all(item["sha256"] == artifacts.get(name) for name, item in local.items()), "artefatos de treino")
    return {"treino": identity(record_file), **local}


def run_stage(args, folder, profile):
    if args.etapa == "publicar-voz":
        from voice_release import run
        return run(args.benchmark, args.aprovacao, args.destino, folder)
    if args.etapa == "treinar-benchmark":
        from voice_benchmark import run
        execution = read_json(folder / "execucao.json")
        evidence = {**execution["entradas"], "implementacao": execution["implementacao"], "ambiente": execution["ambiente"]}
        return run(args, folder, profile, evidence)
    if args.etapa == "construir-dataset":
        from dataset_builder import run
        return run(args.gate, args.curadoria, folder, profile)
    if args.etapa == "preparar-curadoria":
        from curation import queue
        return queue(args.gate, folder)
    if args.etapa == "reavaliar-curadoria":
        from curation import reevaluate
        return reevaluate(args.gate, args.decisoes, folder)
    if args.etapa == "avaliar-qualidade":
        from quality_gate import run
        return run({key: getattr(args, key) for key in QUALITY_STAGES}, folder, profile)
    if args.etapa == "medir-fonetica":
        from phonetics import run
        return run(args.alinhamento, folder, profile)
    if args.etapa == "classificar-emocao":
        from emotion import run
        return run(args.segmentacao, args.prosodia, args.modelo_emocao, folder, profile)
    if args.etapa == "analisar-prosodia":
        from prosody import run
        return run(args.segmentacao, args.alinhamento, args.modelo_identidade, folder, profile)
    if args.etapa == "alinhar":
        from alignment import run
        return run(args.segmentacao, args.transcricao, args.modelo_ctc, folder, profile)
    if args.etapa == "transcrever":
        from transcription import run
        return run(args.baseline, args.segmentacao, (args.modelo_a, args.modelo_b), folder, profile, args.retomar)
    if args.etapa == "inspecionar":
        from inspection import inspect
        return inspect(args.baseline, folder, profile)
    if args.etapa == "segmentar":
        from segmentation import run
        return run(args.baseline, args.inspecao, args.modelo_asr, folder, profile)
    if args.etapa == "preparar":
        from prepare import prepare
        require((args.modelo_asr / "model.bin").is_file(), "snapshot local do faster-whisper")
        prepare(args.origem, folder / "dataset", args.modelo_asr, profile)
        return {}
    if args.etapa == "treinar":
        from training import train
        return train(args.dataset, args.checkpoint_base, folder / "treino", profile)
    from training import export
    trained = read_json(args.treino / "execucao.json")["configuracao_efetiva"]
    require(all(trained["treino"][key] == profile["treino"][key] for key in ("voz", "espeak"))
            and trained["audio"]["taxa_hz"] == profile["audio"]["taxa_hz"], "perfil de exportação incompatível com treino")
    output = folder / "modelo"
    output.mkdir()
    voice = output / (profile["treino"]["voz"] + ".onnx")
    export(args.treino / "treino/best.ckpt", voice, profile)
    shutil.copyfile(args.treino / "treino/voice.onnx.json", voice.with_suffix(".onnx.json"))
    return {}


def output_hashes(folder):
    files = (path for path in folder.rglob("*") if path.is_file()
             and path.name != "execucao.json" and "cache" not in path.relative_to(folder).parts)
    return {path.relative_to(folder).as_posix(): sha256(path) for path in sorted(files)}


def execute(args):
    folder = args.saida.resolve() / f"{args.etapa}-{uuid4().hex}"
    folder.mkdir(parents=True)
    record_path = folder / "execucao.json"
    record = {"versao_contrato": VERSION, "tipo": "execucao-voz", "id": folder.name,
              "etapa": args.etapa, "inicio_utc": now(), "status": "iniciada",
              "perfil": {"caminho": str(args.perfil)}, "configuracao_efetiva": None,
              "ambiente": runtime(), "entradas": {}, "artefatos": {}}
    write_record(record_path, record)
    print(record_path, flush=True)
    try:
        record["configuracao_efetiva"] = load_profile(args.perfil)
        record["perfil"] = identity(args.perfil)
        record["entradas"] = inputs(args)
        source = Path(__file__).resolve().parent
        record["implementacao"] = {path.name: sha256(path) for path in sorted(source.glob("*.py"))}
        write_record(record_path, record)
        record["resultado"] = run_stage(args, folder, record["configuracao_efetiva"])
        record["artefatos"] = output_hashes(folder)
        record["status"] = "concluida"
    except (Exception, KeyboardInterrupt) as error:
        record["status"] = "falhou"
        record["erro"] = {"tipo": type(error).__name__, "mensagem": str(error)}
        raise
    finally:
        record["fim_utc"] = now()
        write_record(record_path, record)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    stages = parser.add_subparsers(dest="etapa", required=True)
    stage_args = {"inspecionar": ("baseline",), "segmentar": ("baseline", "inspecao", "modelo-asr"),
                  "transcrever": ("baseline", "segmentacao", "modelo-a", "modelo-b"),
                  "alinhar": ("segmentacao", "transcricao", "modelo-ctc"),
                  "analisar-prosodia": ("segmentacao", "alinhamento", "modelo-identidade"),
                  "classificar-emocao": ("segmentacao", "prosodia", "modelo-emocao"),
                  "medir-fonetica": ("alinhamento",),
                  "avaliar-qualidade": tuple(QUALITY_STAGES),
                  "preparar-curadoria": ("gate",), "reavaliar-curadoria": ("gate",),
                  "construir-dataset": ("gate", "curadoria"),
                  "treinar-benchmark": ("dataset", "baseline"),
                  "publicar-voz": ("benchmark",),
                  "preparar": ("origem", "modelo-asr"), "treinar": ("dataset", "checkpoint-base"),
                  "exportar": ("treino",)}
    for operation, arguments in stage_args.items():
        stage = stages.add_parser(operation)
        stage.add_argument("--perfil", type=Path, default=DEFAULT_PROFILE)
        stage.add_argument("--saida", type=Path, required=True)
        if operation == "transcrever":
            stage.add_argument("--retomar", type=Path)
        if operation == "reavaliar-curadoria":
            stage.add_argument("--decisoes", type=Path)
        if operation == "treinar-benchmark":
            for option in ("checkpoint-base", "modelo-asr", "python-asr", "python-piper"):
                stage.add_argument("--" + option, type=Path)
        if operation == "publicar-voz":
            stage.add_argument("--aprovacao", type=Path)
            stage.add_argument("--destino", type=Path)
        for argument in arguments:
            stage.add_argument("--" + argument, type=Path, required=True)
    execute(parser.parse_args(argv))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError) as error:
        print(error, file=sys.stderr)
        sys.exit(1)
