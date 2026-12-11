import hashlib
import inspect
import json
import os
from pathlib import Path
import resource
import shutil
import subprocess
import threading
import time
import wave

os.environ['HF_HUB_OFFLINE'] = '1'
os.environ['TRANSFORMERS_OFFLINE'] = '1'
root = Path(__file__).parent / 'stage2-a01'
root.mkdir(exist_ok=False)

def digest(path):
    value = hashlib.sha256()
    with path.open('rb') as source:
        for block in iter(lambda: source.read(1048576), b''):
            value.update(block)
    return value.hexdigest()

def save(name, value):
    (root / name).write_text(json.dumps(value, indent=2, ensure_ascii=False), encoding='utf-8')

inputs = []
for extension in ('wav', 'mp3'):
    source = Path('/mnt/c/Users/eriko/Downloads') / ('Olá Maestro.' + extension)
    before = digest(source)
    target = root / ('original.' + extension)
    shutil.copyfile(source, target)
    assert digest(target) == before == digest(source)
    probe = subprocess.run(['ffprobe', '-v', 'error', '-show_format', '-show_streams', '-of', 'json', str(target)], capture_output=True, text=True, check=True)
    inputs.append({'source': str(source), 'frozen_copy': str(target), 'sha256': before, 'probe': json.loads(probe.stdout)})
save('inputs.json', inputs)
normalized = root / 'pcm16-16khz-mono.wav'
conversion = ['ffmpeg', '-nostdin', '-v', 'error', '-n', '-i', str(root / 'original.wav'), '-map', '0:a:0', '-ac', '1', '-ar', '16000', '-c:a', 'pcm_s16le', str(normalized)]
subprocess.run(conversion, capture_output=True, check=True)
with wave.open(str(normalized), 'rb') as audio:
    duration = audio.getnframes() / audio.getframerate()
    assert audio.getnchannels() == 1 and audio.getframerate() == 16000 and audio.getsampwidth() == 2
save('preparation.json', {'normalized_sha256': digest(normalized), 'duration_seconds': duration, 'command': conversion,
    'processing_applied': ['resampling 44100 Hz to 16000 Hz'], 'capture_processing_before_receipt': 'unknown',
    'capture_end_mode_before_receipt': 'unknown; supplied file', 'vad': False, 'noise_gate_added': False,
    'denoise_added': False, 'automatic_gain_added': False})

model_path = Path('/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace/models--Systran--faster-whisper-medium/snapshots/08e178d48790749d25932bbc082711ddcfdfbc4f')
expected = '9b45e1009dcc4ab601eff815b61d80e60ce3fd8c74c1a14f4a282258286b51ae'
assert digest(model_path / 'model.bin') == expected, 'Checkpoint differs from frozen inventory'
started = time.perf_counter()
from faster_whisper import WhisperModel
import_seconds = time.perf_counter() - started
memory = []
stop = threading.Event()

def monitor():
    while not stop.is_set():
        values = {}
        for line in Path('/proc/meminfo').read_text().splitlines():
            if line.startswith(('MemTotal:', 'MemAvailable:')):
                key, number, _ = line.split()
                values[key.rstrip(':')] = int(number) * 1024
        memory.append(values)
        stop.wait(0.1)

thread = threading.Thread(target=monitor, daemon=True)
thread.start()
record = {'status': 'running', 'model': str(model_path), 'checkpoint_sha256': expected,
          'device': 'cpu', 'compute_type': 'int8', 'cpu_threads': 8, 'num_workers': 1,
          'import_seconds': import_seconds, 'human_literal_reference': None, 'final_intent': None,
          'wer': None, 'cer': None, 'model_residency': 'one medium model; first load of this process, filesystem cache state uncontrolled',
          'asr': []}
try:
    started = time.perf_counter()
    model = WhisperModel(str(model_path), device='cpu', compute_type='int8', cpu_threads=8, num_workers=1, local_files_only=True)
    record['load_seconds'] = time.perf_counter() - started
    parameters = {'language': 'pt', 'beam_size': 5, 'temperature': 0.0, 'condition_on_previous_text': True,
                  'vad_filter': False, 'compression_ratio_threshold': 2.4, 'log_prob_threshold': -1.0, 'no_speech_threshold': 0.6}
    record['decoding_parameters'] = parameters
    for label, path in [('original', root / 'original.wav'), ('normalized', normalized)]:
        started = time.perf_counter()
        iterator, info = model.transcribe(str(path), **parameters)
        segments = [{'start': segment.start, 'end': segment.end, 'text': segment.text,
                     'avg_logprob': segment.avg_logprob, 'no_speech_prob': segment.no_speech_prob} for segment in iterator]
        elapsed = time.perf_counter() - started
        text = ''.join(segment['text'] for segment in segments).strip()
        (root / ('asr-' + label + '.txt')).write_text(text + '\n', encoding='utf-8')
        record['asr'].append({'input': label, 'input_sha256': digest(path), 'raw_text': text, 'segments': segments,
                              'inference_seconds': elapsed, 'rtf': elapsed / duration})
        save('result.json', record)
    record['status'] = 'completed_asr_pending_human_reference'
except Exception as error:
    record['status'] = 'failed'
    record['error'] = repr(error)
    raise
finally:
    stop.set()
    thread.join()
    record['process_peak_rss_bytes'] = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss * 1024
    record['wsl_system_peak_used_bytes_sampled'] = max((sample['MemTotal'] - sample['MemAvailable'] for sample in memory), default=None)
    record['windows_system_peak_ram'] = 'not measured by this WSL process'
    save('result.json', record)
print(json.dumps(record, ensure_ascii=False), flush=True)
