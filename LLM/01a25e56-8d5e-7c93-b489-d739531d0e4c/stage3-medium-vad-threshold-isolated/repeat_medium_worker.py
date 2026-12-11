"""Run CPU medium FP32 and INT8 sequentially in independent processes."""
import hashlib
import json
import os
from pathlib import Path
import resource
import subprocess
import sys
import threading
import time
import unicodedata
import wave
from datetime import datetime, timezone

ROOT = Path(__file__).parent
OUTPUT = Path(os.environ['MEDIUM_TRIAL_OUTPUT'])
MODEL = Path('/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace/models--Systran--faster-whisper-medium/snapshots/08e178d48790749d25932bbc082711ddcfdfbc4f')
AUDIO = ROOT / 'stage2-a01/pcm16-16khz-mono.wav'

def digest(path):
    value = hashlib.sha256()
    with path.open('rb') as source:
        for block in iter(lambda: source.read(1048576), b''):
            value.update(block)
    return value.hexdigest()

def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')

def distance(expected, actual):
    previous = list(range(len(actual) + 1))
    for row, left in enumerate(expected, 1):
        current = [row]
        for column, right in enumerate(actual, 1):
            current.append(min(previous[column] + 1, current[column - 1] + 1,
                               previous[column - 1] + (left != right)))
        previous = current
    return previous[-1]

def normalized(text):
    text = unicodedata.normalize('NFC', text).casefold()
    return ' '.join(''.join(' ' if unicodedata.category(character).startswith('P') else character
                            for character in text).split())

def score(expected, actual):
    words = expected.split()
    word_edits = distance(words, actual.split())
    char_edits = distance(expected, actual)
    return {'wer': word_edits / len(words), 'cer': char_edits / len(expected),
            'word_edits': word_edits, 'character_edits': char_edits,
            'reference_words': len(words), 'reference_characters': len(expected)}

def run_configuration(compute_type):
    started_utc = datetime.now(timezone.utc).isoformat()
    previous = json.loads((ROOT / 'stage2-a01/result.json').read_text(encoding='utf-8-sig')); previous['decoding_parameters']['beam_size'] = 5; previous['decoding_parameters']['condition_on_previous_text'] = False; previous['decoding_parameters']['vad_filter'] = True; previous['decoding_parameters']['vad_parameters'] = {'int8-vad-default': dict(threshold=0.5, min_silence_duration_ms=1000, speech_pad_ms=400), 'int8-vad-sensitive': dict(threshold=0.35, min_silence_duration_ms=1000, speech_pad_ms=400), 'int8-vad-selective': dict(threshold=0.65, min_silence_duration_ms=1000, speech_pad_ms=400)}[sys.argv[1]]
    reference = (ROOT / 'evaluation-a01-v1/human-literal-reference.txt').read_text(encoding='utf-8')
    assert digest(AUDIO) == '514d941d53772ec3602052ae30226c6c7d8824ae641595b4f6bbd3c0c396c341'
    assert digest(MODEL / 'model.bin') == previous['checkpoint_sha256']
    with wave.open(str(AUDIO), 'rb') as audio:
        duration = audio.getnframes() / audio.getframerate()
    samples = []
    stop = threading.Event()

    def monitor():
        while not stop.is_set():
            values = {line.split()[0].rstrip(':'): int(line.split()[1]) * 1024
                      for line in Path('/proc/meminfo').read_text().splitlines()
                      if line.startswith(('MemTotal:', 'MemAvailable:'))}
            samples.append(values['MemTotal'] - values['MemAvailable'])
            stop.wait(0.05)

    thread = threading.Thread(target=monitor, daemon=True)
    thread.start()
    result = {'configuration': compute_type, 'status': 'running', 'started_utc': started_utc,
              'pid': os.getpid(), 'input_sha256': digest(AUDIO), 'duration_seconds': duration,
              'checkpoint_sha256': previous['checkpoint_sha256'], 'device': 'cpu',
              'cpu_threads': 8, 'num_workers': 1, 'random_seed': 42,
              'reference': reference, 'decoding_parameters': previous['decoding_parameters'],
              'trial_count': 1, 'model_state': 'fresh process, first inference; filesystem cache uncontrolled',
              'memory_method': 'Linux ru_maxrss process high-water mark; WSL system used memory sampled every 50 ms'}
    try:
        start = time.perf_counter()
        import ctranslate2
        import faster_whisper
        from faster_whisper import WhisperModel
        result['import_seconds'] = time.perf_counter() - start
        result['runtime_versions'] = {'faster_whisper': faster_whisper.__version__, 'ctranslate2': ctranslate2.__version__}
        ctranslate2.set_random_seed(42)
        start = time.perf_counter()
        model = WhisperModel(str(MODEL), device='cpu', compute_type=compute_type,
                             cpu_threads=8, num_workers=1, local_files_only=True)
        result['load_seconds'] = time.perf_counter() - start
        result['actual_compute_type'] = model.model.compute_type
        if compute_type == 'float32':
            assert result['actual_compute_type'] == 'float32'
        else:
            assert result['actual_compute_type'].startswith('int8')
        start = time.perf_counter()
        iterator, info = model.transcribe(str(AUDIO), **previous['decoding_parameters'])
        segments = [{'start': segment.start, 'end': segment.end, 'text': segment.text,
                     'avg_logprob': segment.avg_logprob, 'no_speech_prob': segment.no_speech_prob}
                    for segment in iterator]
        result['inference_seconds'] = time.perf_counter() - start
        result['rtf'] = result['inference_seconds'] / duration
        result['raw_asr'] = ''.join(segment['text'] for segment in segments).strip()
        result['segments'] = segments
        result['strict'] = score(reference, result['raw_asr'])
        result['normalized'] = score(normalized(reference), normalized(result['raw_asr']))
        result['exact_match'] = result['raw_asr'] == reference
        (OUTPUT / (compute_type + '-asr.txt')).write_text(result['raw_asr'] + '\n', encoding='utf-8')
        result['status'] = 'completed'
    except Exception as error:
        result['status'] = 'failed'
        result['error'] = repr(error)
        raise
    finally:
        stop.set()
        thread.join()
        result['process_peak_rss_bytes'] = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss * 1024
        result['wsl_system_peak_used_bytes_sampled'] = max(samples, default=None)
        result['windows_system_peak_ram'] = None
        result['finished_utc'] = datetime.now(timezone.utc).isoformat()
        save(OUTPUT / (compute_type + '.json'), result)
    print(json.dumps(result, ensure_ascii=False), flush=True)

if len(sys.argv) == 2:
    run_configuration('int8')
else:
    OUTPUT.mkdir(exist_ok=False)
    for directory, field in [('stage2-a01', 'file'), ('evaluation-a01-v1', 'file')]:
        for entry in json.loads((ROOT / directory / 'SHA256SUMS.json').read_text(encoding='utf-8-sig')):
            assert digest(ROOT / directory / entry[field]) == entry['sha256']
    environment = os.environ | {'HF_HUB_OFFLINE': '1', 'TRANSFORMERS_OFFLINE': '1',
                                'PYTHONDONTWRITEBYTECODE': '1', 'CUDA_VISIBLE_DEVICES': ''}
    for compute in ('float32', 'int8'):
        process = subprocess.run([sys.executable, __file__, compute], env=environment,
                                 capture_output=True, text=True, timeout=300)
        (OUTPUT / (compute + '-stdout.txt')).write_text(process.stdout, encoding='utf-8')
        (OUTPUT / (compute + '-stderr.txt')).write_text(process.stderr, encoding='utf-8')
        if process.returncode:
            raise RuntimeError(f'{compute} failed: {process.stderr[-2000:]}')
        print(process.stdout.strip(), flush=True)
    records = [json.loads((OUTPUT / (compute + '.json')).read_text()) for compute in ('float32', 'int8')]
    save(OUTPUT / 'comparison.json', {'run_id': 'A02-medium-fp32-int8-001', 'results': records,
         'method': 'Sequential independent processes; one trial per configuration. Same frozen PCM16 16kHz mono input, reference, model checkpoint and decoding parameters. Strict and normalized Levenshtein WER/CER follow evaluation-a01-v1.',
         'limits': ['Single short sample; no statistical latency conclusion.', 'Filesystem cache and other host activity uncontrolled.', 'Process and WSL system RAM reported separately; Windows global peak unmeasured.']})
    (OUTPUT / 'compare_medium.py').write_bytes(Path(__file__).read_bytes())
    entries = [{'file': path.name, 'sha256': digest(path)} for path in sorted(OUTPUT.iterdir()) if path.is_file()]
    save(OUTPUT / 'SHA256SUMS.json', entries)
    for entry in entries:
        assert digest(OUTPUT / entry['file']) == entry['sha256']
