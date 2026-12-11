import hashlib
import json
from pathlib import Path
import re
import subprocess
import time
import wave

root = Path(__file__).parent / 'fish-audio-corpus'
items = json.loads((root / 'inputs.json').read_text(encoding='utf-8-sig'))
bank = (root / 'reference-bank.md').read_text(encoding='utf-8-sig')
phrases = []
for number, text in re.findall(r'<!--\s*(\d+)\.[^>]*-->\s*([^\n]+)', bank):
    phrases.append({'number': int(number), 'script': re.sub(r'\[[^]]+\]', '', text).strip()})
(root / 'reference-scripts.json').write_text(json.dumps(phrases, indent=2, ensure_ascii=False), encoding='utf-8')
for item in items:
    source = root / item['name']
    assert hashlib.sha256(source.read_bytes()).hexdigest() == item['sha256']
    target = root / (source.stem + '.wav')
    subprocess.run(['ffmpeg', '-v', 'error', '-nostdin', '-n', '-i', str(source), '-ac', '1', '-ar', '16000', '-c:a', 'pcm_s16le', str(target)], check=True)
    probe = subprocess.run(['ffprobe', '-v', 'error', '-show_format', '-show_streams', '-of', 'json', str(source)], capture_output=True, text=True, check=True)
    with wave.open(str(target), 'rb') as audio:
        item['duration_seconds'] = audio.getnframes() / audio.getframerate()
    item['wav'] = target.name
    item['wav_sha256'] = hashlib.sha256(target.read_bytes()).hexdigest()
    item['probe'] = json.loads(probe.stdout)
(root / 'prepared.json').write_text(json.dumps(items, indent=2, ensure_ascii=False), encoding='utf-8')
print(json.dumps({'files': len(items), 'seconds': sum(item['duration_seconds'] for item in items), 'phrases': len(phrases)}, ensure_ascii=False), flush=True)
