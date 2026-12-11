"""Probe imports only in isolated processes. Never construct a model."""
import hashlib
import importlib
import importlib.metadata
import json
import os
from pathlib import Path
import subprocess
import sys
import time

if len(sys.argv) == 2:
    module = sys.argv[1]
    started = time.perf_counter()
    loaded = importlib.import_module(module)
    result = {"module": module, "status": "import_ok", "import_seconds": time.perf_counter() - started,
              "model_load_seconds": None, "inference_seconds": None}
    if module == "ctranslate2":
        result["cpu_compute_types"] = sorted(loaded.get_supported_compute_types("cpu"))
    if module == "faster_whisper":
        distribution = importlib.metadata.distribution("faster-whisper")
        assets = []
        for relative in distribution.files or []:
            if str(relative).endswith(".onnx"):
                path = distribution.locate_file(relative)
                assets.append({"path": str(path), "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
                               "upstream_silero_version": "not independently established"})
        result["bundled_vad_assets"] = assets
    print(json.dumps(result))
    sys.exit(0)

environments = {
    "/home/mestrinari/AI-LAB/venvs/ia-base/bin/python": ["numpy", "ctranslate2", "faster_whisper", "onnxruntime"],
    "/home/mestrinari/AI-LAB/venvs/tts-piper/bin/python": ["numpy", "onnxruntime", "piper"],
}
results = []
environment = os.environ | {"HF_HUB_OFFLINE": "1", "TRANSFORMERS_OFFLINE": "1", "PYTHONDONTWRITEBYTECODE": "1"}
for python, modules in environments.items():
    for module in modules:
        try:
            process = subprocess.run([python, __file__, module], capture_output=True, text=True,
                                     timeout=45, env=environment)
            record = {"python": python, "module": module, "exit_code": process.returncode,
                      "stdout": process.stdout[-4000:], "stderr": process.stderr[-4000:]}
        except subprocess.TimeoutExpired:
            record = {"python": python, "module": module, "status": "import_timeout_45s"}
        results.append(record)
        print(json.dumps({key: value for key, value in record.items() if key != "stderr"}), flush=True)

path = Path(__file__).parent / "baseline-a01" / "runtime-import-probes.json"
path.write_text(json.dumps(results, indent=2), encoding="utf-8")
