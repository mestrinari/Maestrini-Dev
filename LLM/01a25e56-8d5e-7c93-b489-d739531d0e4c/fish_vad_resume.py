import hashlib
import fcntl
import json
import os
from pathlib import Path
import resource
import shutil
import tempfile
import time
import unicodedata

os.environ.update(HF_HUB_OFFLINE='1', TRANSFORMERS_OFFLINE='1', CUDA_VISIBLE_DEVICES='', PYTHONDONTWRITEBYTECODE='1')
root=Path(__file__).parent/'fish-numbered-vad'
items=json.loads((root/'inputs.json').read_text(encoding='utf-8'))
baseline=json.loads((root/'baseline.json').read_text(encoding='utf-8'))

def normalize(text):
    return ' '.join(''.join(' ' if unicodedata.category(ch).startswith('P') else ch for ch in unicodedata.normalize('NFC',text).casefold()).split())

def distance(a,b):
    row=list(range(len(b)+1))
    for i,x in enumerate(a,1):
        current=[i]
        for j,y in enumerate(b,1): current.append(min(row[j]+1,current[-1]+1,row[j-1]+(x!=y)))
        row=current
    return row[-1]

model_dir=Path('/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace/models--Systran--faster-whisper-medium/snapshots/08e178d48790749d25932bbc082711ddcfdfbc4f')
expected=baseline['model_sha256']
def hash_file(path):
    h=hashlib.sha256()
    with path.open('rb') as f:
        for chunk in iter(lambda:f.read(1024*1024),b''): h.update(chunk)
    return h.hexdigest()
lock = (root/'.vad-resume.lock').open('a')
fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
thresholds = (0.35, 0.5, 0.65)
order = [(item['number'], threshold) for item in items for threshold in thresholds]
assert len(order) == len(set(order)) == 105
progress = root/'vad-progress.json'
results = json.loads(progress.read_text(encoding='utf-8'))['results']
done = {(row['number'], row['threshold']) for row in results}
assert len(done) == len(results) == 86 and done <= set(order)
by_number = {item['number']:item for item in items}
assert len(by_number) == 35
for item, base in zip(items, baseline['results'], strict=True):
    assert item['number']==base['number'] and hash_file(root/item['wav'])==item['wav_sha256']
print(f'Validado: {len(done)} combinações existentes, {len(order)-len(done)} faltantes.', flush=True)
assert hash_file(model_dir/'model.bin')==expected

def atomic_json(path, data):
    with tempfile.NamedTemporaryFile(mode='w', encoding='utf-8', dir=path.parent,
                                     prefix='.'+path.name+'.', delete=False) as tmp:
        temporary = Path(tmp.name)
        try:
            json.dump(data, tmp, ensure_ascii=False, indent=2, allow_nan=False)
            tmp.flush()
            os.fsync(tmp.fileno())
            tmp.close()
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)

import ctranslate2
from faster_whisper import WhisperModel
ctranslate2.set_random_seed(42)
with tempfile.TemporaryDirectory(prefix='panda-fish-medium-',dir='/home/mestrinari/AI-LAB') as tmp:
    local=Path(tmp)/'model'
    shutil.copytree(model_dir,local)
    assert hash_file(local/'model.bin')==expected
    model=WhisperModel(str(local),device='cpu',compute_type='int8',cpu_threads=8,num_workers=1,local_files_only=True)
    for item, base in zip(items,baseline['results'],strict=True):
        for threshold in thresholds:
            key = (item['number'], threshold)
            if key in done:
                continue
            start=time.perf_counter()
            iterator,info=model.transcribe(str(root/item['wav']),language='pt',beam_size=5,temperature=0.0,condition_on_previous_text=False,
                vad_filter=True,vad_parameters={'threshold':threshold,'min_silence_duration_ms':1000,'speech_pad_ms':400})
            segments=[{'start':s.start,'end':s.end,'text':s.text} for s in iterator]
            text=''.join(s['text'] for s in segments).strip()
            ref=normalize(item['script_reference']); actual=normalize(text)
            base_text=normalize(base['raw_asr'])
            result={'number':item['number'],'threshold':threshold,'text':text,'segments':segments,'seconds':time.perf_counter()-start,
                'script_wer':distance(ref.split(),actual.split())/len(ref.split()),'script_cer':distance(ref,actual)/len(ref),
                'baseline_asr_word_distance':distance(base_text.split(),actual.split()),'baseline_asr_text':base['raw_asr'],
                'script_reference_status':'source script, not human-verified literal audio',
                'vad_speech_duration_seconds':info.duration_after_vad}
            results.append(result)
            done.add(key)
            atomic_json(progress, {'results':results})
            print(json.dumps({'file':item['number'],'threshold':threshold,'completed':len(done),'total':len(order)}), flush=True)
assert done == set(order)
index = {(row['number'],row['threshold']):row for row in results}
references = {item['number']:normalize(item['script_reference']) for item in items}
word_count = sum(len(ref.split()) for ref in references.values())
character_count = sum(len(ref) for ref in references.values())
baseline_index = {row['number']:row for row in baseline['results']}
def summarize(texts):
    word_errors = sum(distance(references[number].split(), text.split()) for number,text in texts.items())
    character_errors = sum(distance(references[number], text) for number,text in texts.items())
    return dict(files=len(texts), reference_words=word_count, word_errors=word_errors, wer=word_errors/word_count,
                reference_characters=character_count, character_errors=character_errors, cer=character_errors/character_count)
comparisons = []
for threshold in thresholds:
    group = [index[(number,threshold)] for number in references]
    comparisons.append(dict(threshold=threshold, **summarize({row['number']:normalize(row['text']) for row in group}),
        baseline_asr_word_distance_total=sum(row['baseline_asr_word_distance'] for row in group),
        vad_speech_duration_seconds=sum(row['vad_speech_duration_seconds'] for row in group)))
report = {'model_sha256':expected,'parameters':{'language':'pt','beam_size':5,'temperature':0,'condition_on_previous_text':False,'silence_ms':1000,'pad_ms':400},
          'method':'35 common recordings per threshold; 86 preserved historical results and 19 resumed in a new worker session. WER and CER are weighted by reference length.',
          'reference_status':'Source scripts, not human-verified against recorded speech.',
          'baseline_without_vad':summarize({number:normalize(row['raw_asr']) for number,row in baseline_index.items()}),
          'comparisons':comparisons,'results':[index[key] for key in order]}
atomic_json(root/'vad-comparison.json',report)
print(json.dumps({'final':str(root/'vad-comparison.json'),'comparisons':comparisons}),flush=True)
