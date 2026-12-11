import hashlib
import json
import os
from pathlib import Path
import resource
import time
import tempfile
import shutil
from datetime import datetime, timezone

os.environ.update(HF_HUB_OFFLINE='1', TRANSFORMERS_OFFLINE='1', CUDA_VISIBLE_DEVICES='', PYTHONDONTWRITEBYTECODE='1')
root = Path(__file__).parent / 'fish-audio-corpus'
items = json.loads((root / 'prepared.json').read_text(encoding='utf-8'))
model_dir = Path('/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace/models--Systran--faster-whisper-medium/snapshots/08e178d48790749d25932bbc082711ddcfdfbc4f')
sha = hashlib.sha256()
with (model_dir / 'model.bin').open('rb') as source:
    for block in iter(lambda: source.read(1048576), b''):
        sha.update(block)
assert sha.hexdigest() == '9b45e1009dcc4ab601eff815b61d80e60ce3fd8c74c1a14f4a282258286b51ae'
import ctranslate2
import faster_whisper
from faster_whisper import WhisperModel
ctranslate2.set_random_seed(42)
start = time.perf_counter()
temporary = tempfile.TemporaryDirectory(prefix='panda-fish-medium-', dir='/home/mestrinari/AI-LAB')
local_model = Path(temporary.name) / 'model'
shutil.copytree(model_dir, local_model, symlinks=False)
assert hashlib.file_digest((local_model / 'model.bin').open('rb'), 'sha256').hexdigest() == sha.hexdigest()
model = WhisperModel(str(local_model), device='cpu', compute_type='int8', cpu_threads=8, num_workers=1, local_files_only=True)
load = time.perf_counter() - start
parameters = dict(language='pt', beam_size=5, temperature=0.0, condition_on_previous_text=False, vad_filter=False,
                  compression_ratio_threshold=2.4, log_prob_threshold=-1.0, no_speech_threshold=0.6)
results = []
for item in items:
    wav = root / item['wav']
    assert hashlib.sha256(wav.read_bytes()).hexdigest() == item['wav_sha256']
    start = time.perf_counter()
    iterator, info = model.transcribe(str(wav), **parameters)
    segments = [{'start': part.start, 'end': part.end, 'text': part.text} for part in iterator]
    elapsed = time.perf_counter() - start
    result = {'name': item['name'], 'input_sha256': item['wav_sha256'], 'duration_seconds': item['duration_seconds'],
              'raw_asr': ''.join(part['text'] for part in segments).strip(), 'segments': segments,
              'inference_seconds': elapsed, 'rtf': elapsed / item['duration_seconds'],
              'process_peak_rss_bytes_to_date': resource.getrusage(resource.RUSAGE_SELF).ru_maxrss * 1024}
    results.append(result)
    (root / 'asr-baseline-progress.json').write_text(json.dumps({'model_load_seconds': load, 'parameters': parameters, 'results': results}, indent=2, ensure_ascii=False), encoding='utf-8')
    print(json.dumps({'done': len(results), 'total': len(items), 'name': item['name'], 'seconds': elapsed}, ensure_ascii=False), flush=True)
(root / 'asr-baseline.json').write_text(json.dumps({'created_utc': datetime.now(timezone.utc).isoformat(),
    'model_sha256': sha.hexdigest(), 'compute_type': model.model.compute_type, 'cpu_threads': 8,
    'faster_whisper': faster_whisper.__version__, 'ctranslate2': ctranslate2.__version__, 'model_load_seconds': load,
    'parameters': parameters, 'results': results, 'status': 'provisional ASR for matching; no human reference verified'}, indent=2, ensure_ascii=False), encoding='utf-8')
temporary.cleanup()
