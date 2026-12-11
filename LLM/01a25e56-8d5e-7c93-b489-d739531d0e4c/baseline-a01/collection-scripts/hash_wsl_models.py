"""Stream local weights through SHA-256, one file at a time, with no model load."""
import hashlib
import json
import os
from pathlib import Path
import subprocess

output = Path(__file__).parent / "baseline-a01" / "wsl-model-manifest.json"
roots = [
    Path("/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos"),
    Path("/home/mestrinari/.cache/huggingface/hub"),
    Path("/home/mestrinari/.cache/torch/hub/checkpoints"),
    Path("/mnt/c/Users/eriko/AppData/Local/MaestriniDev/PetAi/Models"),
]
extensions = {".bin", ".safetensors", ".pt", ".pth", ".ckpt", ".onnx", ".gguf", ".th"}
weights = []
snapshots = []
errors = []
hashed = {}

def hash_file(path):
    resolved = path.resolve(strict=True)
    before = resolved.stat()
    identity = (str(resolved), before.st_size, before.st_mtime_ns)
    if identity not in hashed:
        digest = hashlib.sha256()
        with resolved.open("rb") as source:
            for block in iter(lambda: source.read(1024 * 1024), b""):
                digest.update(block)
        after = resolved.stat()
        if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
            raise OSError(f"File changed during hashing: {path}")
        hashed[identity] = digest.hexdigest()
    return {"path": str(path), "resolved_path": str(resolved), "bytes": before.st_size,
            "mtime_ns": before.st_mtime_ns, "sha256": hashed[identity]}

for root in roots:
    if not root.exists():
        errors.append({"path": str(root), "status": "missing"})
        continue
    for directory, directories, names in os.walk(root):
        directories[:] = [name for name in directories if name not in {"Ollama", ".git"}]
        directory = Path(directory)
        if directory.parent.name == "snapshots":
            snapshot = {"path": str(directory), "revision": directory.name, "files": []}
            for name in ("config.json", "tokenizer.json", "preprocessor_config.json"):
                path = directory / name
                if path.is_file():
                    snapshot["files"].append(hash_file(path))
            snapshots.append(snapshot)
        for name in names:
            path = directory / name
            if path.suffix.lower() not in extensions:
                continue
            try:
                weights.append(hash_file(path))
            except OSError as error:
                errors.append({"path": str(path), "error": str(error)})

repositories = []
for path in sorted(Path("/home/mestrinari/AI-LAB/repos").iterdir()):
    if not (path / ".git").exists():
        continue
    result = subprocess.run(["git", "-C", str(path), "rev-parse", "HEAD"], text=True, capture_output=True, timeout=10)
    repositories.append({"path": str(path), "revision": result.stdout.strip(), "error": result.stderr.strip(), "exit_code": result.returncode})

manifest = {"weights": weights, "huggingface_snapshots": snapshots, "repositories": repositories,
            "errors": errors, "trust": "Observed local hashes. Provenance approval not established by this inventory.",
            "measurement": "Sequential streaming SHA-256 with 1 MiB buffers; no inference or model load."}
output.write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
print(json.dumps({"weights": len(weights), "unique_hashed_files": len(hashed), "snapshots": len(snapshots),
                  "errors": errors, "output": str(output)}, ensure_ascii=False))
