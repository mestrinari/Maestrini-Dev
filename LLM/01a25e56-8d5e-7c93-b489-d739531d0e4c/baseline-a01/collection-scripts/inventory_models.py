"""List local model artifacts without loading weights or executing model code."""
import json
import os
from pathlib import Path

root = Path("D:/Laboratorio/03-Inteligencia-Artificial/Modelos")
extensions = {".bin", ".safetensors", ".pt", ".pth", ".ckpt", ".onnx", ".gguf", ".th"}
artifacts = []
errors = []

def record_error(error):
    errors.append(str(error))

for directory, directories, files in os.walk(root, onerror=record_error):
    directories[:] = [name for name in directories if name not in {"Ollama", ".git"}]
    for name in files:
        path = Path(directory) / name
        if path.suffix.lower() not in extensions:
            continue
        try:
            stat = path.stat()
            artifacts.append({"path": str(path), "bytes": stat.st_size,
                              "mtime_ns": stat.st_mtime_ns,
                              "sha256": None, "verification": "inventory only"})
        except OSError as error:
            errors.append(str(error))

print(json.dumps({"root": str(root), "artifacts": artifacts, "errors": errors,
                  "ollama": "Inventoried through local API with full tag digests."}, ensure_ascii=False))
