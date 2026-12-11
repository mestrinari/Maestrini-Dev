"""Repeat the frozen medium comparison, sequentially, three times per precision."""
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import statistics
import subprocess
import sys

ROOT = Path(__file__).parent
SOURCE = ROOT / 'stage3-medium-fp32-int8'
OUTPUT = ROOT / 'stage3-medium-vad-threshold-isolated'

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')

for directory in (SOURCE, ROOT / 'stage2-a01', ROOT / 'evaluation-a01-v1'):
    for entry in json.loads((directory / 'SHA256SUMS.json').read_text(encoding='utf-8-sig')):
        assert digest(directory / entry['file']) == entry['sha256'], entry['file']

OUTPUT.mkdir(exist_ok=False)
worker_source = SOURCE / 'compare_medium.py'
worker = ROOT / 'repeat_medium_worker.py'
original = worker_source.read_text(encoding='utf-8')
old = "OUTPUT = ROOT / 'stage3-medium-fp32-int8'"
assert original.count(old) == 1
worker.write_text(original.replace(old, "OUTPUT = Path(os.environ['MEDIUM_TRIAL_OUTPUT'])" ).replace("run_configuration(sys.argv[1])", "run_configuration('int8')" ).replace("previous = json.loads((ROOT / 'stage2-a01/result.json').read_text(encoding='utf-8-sig'))", "previous = json.loads((ROOT / 'stage2-a01/result.json').read_text(encoding='utf-8-sig')); previous['decoding_parameters']['beam_size'] = 5; previous['decoding_parameters']['condition_on_previous_text'] = False; previous['decoding_parameters']['vad_filter'] = True; previous['decoding_parameters']['vad_parameters'] = {'int8-vad-default': dict(threshold=0.5, min_silence_duration_ms=1000, speech_pad_ms=400), 'int8-vad-sensitive': dict(threshold=0.35, min_silence_duration_ms=1000, speech_pad_ms=400), 'int8-vad-selective': dict(threshold=0.65, min_silence_duration_ms=1000, speech_pad_ms=400)}[sys.argv[1]]"), encoding='utf-8')

records = []
environment = os.environ | {'HF_HUB_OFFLINE': '1', 'TRANSFORMERS_OFFLINE': '1',
                            'PYTHONDONTWRITEBYTECODE': '1', 'CUDA_VISIBLE_DEVICES': ''}
for repetition in range(1, 4):
    for precision in ('int8-vad-default', 'int8-vad-sensitive', 'int8-vad-selective'):
        run_id = f'{precision}-{repetition}'
        run_directory = OUTPUT / run_id
        run_directory.mkdir()
        process = subprocess.run([sys.executable, str(worker), precision],
                                 env=environment | {'MEDIUM_TRIAL_OUTPUT': str(run_directory)},
                                 capture_output=True, text=True, timeout=300)
        (run_directory / 'stdout.txt').write_text(process.stdout, encoding='utf-8')
        (run_directory / 'stderr.txt').write_text(process.stderr, encoding='utf-8')
        if process.returncode:
            save(OUTPUT / 'failure.json', {'run_id': run_id, 'exit_code': process.returncode,
                                         'stderr': process.stderr, 'completed_runs': records})
            raise RuntimeError(f'{run_id} failed; results retained in {run_directory}')
        result = json.loads((run_directory / ('int8.json')).read_text(encoding='utf-8'))
        result['trial_id'] = run_id
        result['repetition'] = repetition
        result['parent_run_id'] = 'A02-medium-three-trials-001'
        if records:
            assert datetime.fromisoformat(records[-1]['finished_utc']) < datetime.fromisoformat(result['started_utc'])
        records.append(result)
        save(run_directory / 'trial.json', result)
        save(OUTPUT / 'progress.json', {'completed': len(records), 'planned': 9, 'results': records})
        print(json.dumps({'trial': run_id, 'completed': len(records),
                          'load_seconds': result['load_seconds'], 'inference_seconds': result['inference_seconds'],
                          'rtf': result['rtf'], 'peak_rss_bytes': result['process_peak_rss_bytes'],
                          'wer': result['normalized']['wer'], 'cer': result['normalized']['cer']}, ensure_ascii=False), flush=True)

summary = []
previous = json.loads((SOURCE / 'comparison.json').read_text(encoding='utf-8'))['results']
for precision in ('int8-vad-default', 'int8-vad-sensitive', 'int8-vad-selective'):
    group = [record for record in records if record['trial_id'].startswith(precision + '-')]
    baseline = next(record for record in previous if record['configuration'] == 'int8')
    for record in group:
        for key in ('input_sha256', 'checkpoint_sha256', 'runtime_versions',
                    'cpu_threads', 'num_workers', 'actual_compute_type', 'reference', 'random_seed'):
            assert record[key] == baseline[key], (record['trial_id'], key)
    metrics = {}
    for key in ('load_seconds', 'inference_seconds', 'rtf', 'process_peak_rss_bytes', 'wsl_system_peak_used_bytes_sampled'):
        values = [record[key] for record in group]
        metrics[key] = {'median': statistics.median(values), 'minimum': min(values), 'maximum': max(values), 'values': values}
    stability = {}
    for method in ('strict', 'normalized'):
        pairs = [(record[method]['wer'], record[method]['cer']) for record in group]
        stability[method] = {'stable_across_three_trials': len(set(pairs)) == 1,
                             'all_match_previous_comparison': all(pair == (baseline[method]['wer'], baseline[method]['cer']) for pair in pairs),
                             'wer_values': [pair[0] for pair in pairs], 'cer_values': [pair[1] for pair in pairs]}
    summary.append({'configuration': precision, 'actual_compute_type': group[0]['actual_compute_type'],
                    'trial_count': len(group), 'metrics': metrics, 'stability': stability,
                    'unique_transcriptions': sorted({record['raw_asr'] for record in group}),
                    'transcription_matches_previous': all(record['raw_asr'] == baseline['raw_asr'] for record in group)})

save(OUTPUT / 'summary.json', {'run_id': 'A02-medium-three-trials-001',
     'method': 'Six fresh processes, INT8 VAD thresholds 0.5, 0.35 and 0.65, silence 1000ms and padding 400ms, repeated three times, strictly sequential. First inference per process, eight CPU threads, one worker, seed 42, VAD enabled in every configuration. Same frozen 16kHz PCM16 mono sample and human reference.',
     'scoring': 'Same strict and normalized Levenshtein WER/CER as the frozen evaluation-a01-v1. Normalized scoring preserves accents, casefolds, removes punctuation and collapses whitespace.',
     'worker_source_sha256': digest(worker_source), 'worker_derivation': 'Only output directory assignment changed to a per-trial environment variable.',
     'previous_comparison_sha256': digest(SOURCE / 'comparison.json'), 'sequential_execution_verified': True,
     'summary': summary, 'results': records,
     'limits': ['Same short sample and fixed seed; no dataset-level accuracy conclusion.',
                'Filesystem cache and host activity uncontrolled; alternation reduces fixed grouping by precision.',
                'RAM is process peak RSS. WSL sampled system memory is separate; global Windows peak is unmeasured.']})
(OUTPUT / 'repeat_medium.py').write_bytes(Path(__file__).read_bytes())
(OUTPUT / 'repeat_medium_worker.py').write_bytes(worker.read_bytes())
entries = [{'file': path.relative_to(OUTPUT).as_posix(), 'sha256': digest(path)}
           for path in sorted(OUTPUT.rglob('*')) if path.is_file()]
save(OUTPUT / 'SHA256SUMS.json', entries)
for entry in entries:
    assert digest(OUTPUT / entry['file']) == entry['sha256']
print('All nine trials completed, summarized and verified.', flush=True)
