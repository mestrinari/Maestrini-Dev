"""Read installed distribution metadata without importing ML runtimes."""
import importlib.metadata
import json
import platform
import sys
from pathlib import Path
import subprocess

if "--all-wsl" in sys.argv:
    for executable in sorted(Path("/home/mestrinari/AI-LAB/venvs").glob("*/bin/python")):
        result = subprocess.run([str(executable), __file__], capture_output=True, text=True, timeout=30)
        if result.returncode == 0:
            print(result.stdout.strip())
        else:
            print(json.dumps({"executable": str(executable), "error": result.stderr.strip(), "exit_code": result.returncode}))
    sys.exit(0)

packages = {}
for distribution in importlib.metadata.distributions():
    name = distribution.metadata.get("Name")
    if name:
        packages[name] = distribution.version

print(json.dumps({
    "executable": sys.executable,
    "prefix": sys.prefix,
    "base_prefix": sys.base_prefix,
    "python": sys.version,
    "platform": platform.platform(),
    "packages": dict(sorted(packages.items(), key=lambda item: item[0].lower())),
    "validation": "distribution metadata only; imports, inference and native library compatibility untested"
}, ensure_ascii=False))
