import hashlib
import json
import os
from pathlib import Path
import re
import resource
import shutil
import subprocess
import tempfile
import time
import unicodedata
import wave

os.environ.update(HF_HUB_OFFLINE='1', TRANSFORMERS_OFFLINE='1', CUDA_VISIBLE_DEVICES='', PYTHONDONTWRITEBYTECODE='1')
root = Path(__file__).parent / 'fish-numbered-vad'
root.mkdir(exist_ok=False)
source_root = Path('/mnt/d/Laboratorio/02-Desenvolvimento/Desktop/Maestrini Dev/Panda/docs/Fish')
bank = Path('/mnt/c/Users/eriko/Downloads/banco_de_frases_emocionais_fish_audio.md').read_text(encoding='utf-8-sig')
scripts = {int(number): re.sub(r'\s+', ' ', re.sub(r'\[[^]]+\]', '', text)).strip()
           for number, text in re.findall(r'<!--\s*(\d+)\.[^>]*-->\s*([^\n]+)', bank)}
numbers = list(range(1,12)) + list(range(13,32)) + list(range(36,41))
items = []
for number in numbers:
    matches = list(source_root.glob(f'{number}. *.mp3'))
    assert len(matches) == 1 and number in scripts, (number, matches)
    source = matches[0]
    frozen = root / f'{number:02d}.mp3'
    shutil.copyfile(source, frozen)
    digest = hashlib.sha256(frozen.read_bytes()).hexdigest()
    assert digest == hashlib.sha256(source.read_bytes()).hexdigest()
    wav = root / f'{number:02d}.wav'
    subprocess.run(['ffmpeg','-v','error','-nostdin','-n','-i',str(frozen),'-ac','1','-ar','16000','-c:a','pcm_s16le',str(wav)],check=True)
    with wave.open(str(wav),'rb') as audio:
        duration = audio.getnframes() / audio.getframerate()
    items.append({'number':number,'source':str(source),'mp3_sha256':digest,'wav_sha256':hashlib.sha256(wav.read_bytes()).hexdigest(),
                  'wav':wav.name,'duration_seconds':duration,'script_reference':scripts[number]})
(root/'inputs.json').write_text(json.dumps(items,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({'prepared':len(items),'duration_seconds':sum(item['duration_seconds'] for item in items)}),flush=True)
model_dir=Path('/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/HuggingFace/models--Systran--faster-whisper-medium/snapshots/08e178d48790749d25932bbc082711ddcfdfbc4f')
expected='9b45e1009dcc4ab601eff815b61d80e60ce3fd8c74c1a14f4a282258286b51ae'
def hash_file(path):
    h=hashlib.sha256()
    with path.open('rb') as f:
        for chunk in iter(lambda:f.read(1024*1024),b''): h.update(chunk)
    return h.hexdigest()
assert hash_file(model_dir/'model.bin')==expected
import ctranslate2
from faster_whisper import WhisperModel
ctranslate2.set_random_seed(42)
start=time.perf_counter()
with tempfile.TemporaryDirectory(prefix='panda-fish-medium-',dir='/home/mestrinari/AI-LAB') as temporary:
    local=Path(temporary)/'model'
    shutil.copytree(model_dir,local)
    assert hash_file(local/'model.bin')==expected
    model=WhisperModel(str(local),device='cpu',compute_type='int8',cpu_threads=8,num_workers=1,local_files_only=True)
    load=time.perf_counter()-start
    print(json.dumps({'model_loaded':True,'copy_and_load_seconds':load}),flush=True)
    results=[]
    for item in items:
        start=time.perf_counter()
        segments, info=model.transcribe(str(root/item['wav']),language='pt',beam_size=5,temperature=0.0,condition_on_previous_text=False,vad_filter=False)
        segments=[{'start':s.start,'end':s.end,'text':s.text} for s in segments]
        record={'number':item['number'],'raw_asr':''.join(s['text'] for s in segments).strip(),'segments':segments,'inference_seconds':time.perf_counter()-start,'process_peak_rss_bytes':resource.getrusage(resource.RUSAGE_SELF).ru_maxrss*1024}
        results.append(record)
        (root/'baseline-progress.json').write_text(json.dumps({'model_sha256':expected,'parameters':{'vad_filter':False,'beam_size':5,'temperature':0,'condition_on_previous_text':False},'results':results},ensure_ascii=False,indent=2),encoding='utf-8')
        print(json.dumps({'completed':len(results),'number':item['number'],'seconds':record['inference_seconds']}),flush=True)
    (root/'baseline.json').write_text(json.dumps({'model_sha256':expected,'copy_and_load_seconds':load,'results':results,'reference_status':'source script, not independently verified against audio'},ensure_ascii=False,indent=2),encoding='utf-8')
