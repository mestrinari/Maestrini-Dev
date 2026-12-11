"""Build a verifiable inventory snapshot. Experimental metrics remain unset."""
import hashlib
import json
from pathlib import Path
import shutil

root = Path(__file__).parent / "baseline-a01"

def read(name):
    return json.loads((root / name).read_text(encoding="utf-8-sig"))

environments = [json.loads(line) for line in (root / "wsl-python-inventory.jsonl").read_text(encoding="utf-8-sig").splitlines() if line.strip()]
tags = read("ollama-tags.json")["models"]
model_manifest = read("wsl-model-manifest.json")
settings = read("application-settings.json")

requested_tags = ["qwen2.5:3b", "qwen2.5:7b", "Qwen3-4B-Instruct", "qwen3:4b",
                  "qwen3.5:0.8b", "qwen3.5:2b", "qwen3.5:4b", "qwen3.5:9b",
                  "qwen3.5:27b", "qwen3.5:35b", "gemma4:e2b", "gemma4:12b", "gemma4:26b"]
present_tags = {model["name"] for model in tags}

baseline = {
    "schema_version": 1,
    "stage": "Etapa 1 — inventário preparatório do ensaio A01",
    "status": "Inventário dos caminhos inspecionados concluído. Ensaio A01 aguarda fala e referência humana literal.",
    "capture": read("capture.json"),
    "hardware": read("hardware.json"),
    "scope": {
        "models_roots": ["D:/Laboratorio/03-Inteligencia-Artificial/Modelos", "/home/mestrinari/.cache/huggingface/hub", "/home/mestrinari/.cache/torch/hub/checkpoints", "C:/Users/eriko/AppData/Local/MaestriniDev/PetAi/Models"],
        "python_roots": ["/home/mestrinari/AI-LAB/venvs", "workspace/.venv"],
        "limitations": ["Absência refere-se aos caminhos e ambientes inspecionados, sem busca global no computador.", "Metadados de distribuição não comprovam compatibilidade de importação. As sondas executadas constam em arquivo separado.", "As métricas da API Ollama são metadados declarados. Não houve requisição de geração, embedding ou carga de modelo."]
    },
    "ollama": {
        "version": read("ollama-version.json"),
        "models": [{"tag": entry["name"], "digest": entry["digest"], "bytes": entry["size"], "details": entry["details"]} for entry in tags],
        "residents_before": read("ollama-residents-before.json"),
        "residents_after_metadata_queries": read("ollama-residents-after.json"),
        "requested_exact_tags_missing": [tag for tag in requested_tags if tag not in present_tags],
        "identity": "Full digests reported by the local server. Model blobs were not independently rehashed."
    },
    "wsl": {"distribution": "Ubuntu", "version": "26.04.1 LTS", "wsl_version": 2,
            "state_before": "Stopped", "inventory_started_distribution": True,
            "python_environments": environments},
    "asr": {
        "faster_whisper_runtime": {"python": "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python", "faster-whisper": "1.2.1", "ctranslate2": "4.9.1", "onnxruntime": "1.32.0", "import_probes": "passed", "cpu_compute_types": ["float32", "int8", "int8_float32"]},
        "cached_whisper_models": ["tiny", "base", "small", "medium"],
        "comparison_models_not_found_in_inspected_caches": ["large-v3", "large-v3-turbo", "large-v2", "whisper-pt/cv16", "Qwen3-ASR", "Parakeet", "Nemotron"],
        "windows_declared_Whisper_net": "1.9.1",
        "windows_existing_binaries": read("windows-whisper-binaries.json"),
        "windows_default_model_directory": "missing",
        "wsl_source_profile": {"device": "cpu", "compute_type": "int8", "cpu_threads": 8, "language": "pt", "beam_size": 5, "vad_filter": True, "evidence": "Frozen WslWhisperService.cs, code-derived; no ASR execution observed."},
        "vad": {"bundled_asset": "silero_vad_v6.onnx", "sha256": "4cbf549b8326f60f80f2536d9eefeb450a9abe83365a098031c89719f1be17d2", "exact_upstream_release": None, "silero_6_2_2_or_6_3": "not established", "webrtc_package": "not found in inventoried environments"}
    },
    "rag": {"weights_found": ["paraphrase-multilingual-MiniLM-L12-v2", "bge-m3:latest", "qwen3-embedding:0.6b", "nomic-embed-text:latest"], "rerankers": "No Qwen3-Reranker or BGE reranker runtime/checkpoint found in inspected environments and caches.", "minilm": "Two local artifacts with different hashes recorded separately. No equivalence assumed."},
    "tts": {"piper_version": "1.8.0", "runtime_import": "passed", "voices": ["pt_BR-cadu-medium", "pt_BR-edresson-low", "pt_BR-faber-medium", "pt_BR-jeff-medium"], "other_requested_engines": "Kokoro, Pocket TTS, Tiny-Voca and Chatterbox not found in inspected environments/caches."},
    "application_settings": settings,
    "llm_configuration": {
        "configured_primary_model": "qwen3:4b",
        "persisted_keep_alive": "30m",
        "proofreader_temperature": 0.1,
        "proofreader_auto_run": False,
        "chat_temperature_from_source": 0,
        "model_qwen3_4b_temperature_from_show": 0.6,
        "context_threads_gpu_observed": None,
        "interpretation": "Stored settings, model defaults and source request parameters are distinct evidence. Effective inference parameters remain unobserved. No persisted settings changed."
    },
    "memory": {"snapshot": read("memory-snapshot.json"), "peak_ram_bytes": None, "interpretation": "Point-in-time values. Windows and WSL counters must not be added, since WSL consumes host resources."},
    "next_experiment": {
        "id": "A01",
        "stage": "Etapa 2 — captura manual sem VAD",
        "status": "pending_user_speech_input",
        "input_audio": None, "input_sha256": None,
        "asr_raw": None, "human_literal_reference": None, "final_intent": None,
        "load_seconds": None, "inference_seconds": None, "peak_ram_bytes": None,
        "wer": None, "cer": None, "rtf": None,
        "controls": {"manual_stop": True, "vad_filter": False, "noise_gate": False, "denoise": False, "automatic_gain": False, "preserve_native_original": True, "asr_wav": "PCM signed 16-bit, 16000 Hz, mono", "concurrent_models": 1},
        "reference_rule": "Human literal reference and intended output require user input. Never derive ground truth from an ASR or LLM output.",
        "measurement_rule": "Separate runtime import, model load and inference. Consume the entire faster-whisper generator. Record both process and system memory, cold/warm state, parameters, and output hashes."
    },
    "approved_operational_context": {"main_distribution": "self-contained bootstrapper", "classic_inno": "only for identified legacy demand", "elevated_cycle": "pending restorable Windows environment", "upgrade_baseline": "local previous build must have version/identity/hash frozen before release", "required_release_inference": "core features enabled in the current setup; heavy optional workers can be unavailable with explicit diagnostics", "manual_environments": "no automatic installation or changes"},
    "manual": read("manual-source.json"),
    "manifest_files": {"weights": "wsl-model-manifest.json", "worker_sources": "source-hashes.json", "runtime_imports": "runtime-import-probes.json"},
    "execution": {"model_loads": 0, "inference_runs": 0, "packages_installed": 0, "repo_source_edits": 0}
}

(root / "baseline.json").write_text(json.dumps(baseline, indent=2, ensure_ascii=False), encoding="utf-8")
for name in ("inventory_python.py", "inventory_models.py", "collect_baseline.ps1", "hash_wsl_models.py", "probe_runtimes.py", "seal_baseline.py"):
    target = root / "collection-scripts" / name
    target.parent.mkdir(exist_ok=True)
    shutil.copyfile(Path(__file__).parent / name, target)

checksums = []
for path in sorted(root.rglob("*")):
    if path.is_file() and path.name != "SHA256SUMS.json":
        checksums.append({"path": path.relative_to(root).as_posix(), "sha256": hashlib.sha256(path.read_bytes()).hexdigest(), "bytes": path.stat().st_size})
manifest_path = root / "SHA256SUMS.json"
manifest_path.write_text(json.dumps(checksums, indent=2), encoding="utf-8")
for entry in checksums:
    assert hashlib.sha256((root / entry["path"]).read_bytes()).hexdigest() == entry["sha256"]
print(json.dumps({"files_verified": len(checksums), "baseline": str(root / "baseline.json"), "seal_sha256": hashlib.sha256(manifest_path.read_bytes()).hexdigest()}))
