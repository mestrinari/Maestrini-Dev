"""Segmentação e segundo passe ASR, com entrada compatível com a baseline v1."""

import csv
import difflib
import json
import re
import unicodedata
import wave

import numpy as np
from faster_whisper import WhisperModel

from contracts import VERSION, read_dataset, read_json, require, sha256

def tokens(text):
    return re.findall(r"\w+", unicodedata.normalize("NFC", text.casefold()))
def similarity(left, right):
    return difflib.SequenceMatcher(None, tokens(left), tokens(right), autojunk=False).ratio()
def recognize(path, model, asr):
    segments, _ = model.transcribe(str(path), language=asr["idioma"], beam_size=asr["beam_size"], temperature=asr["temperatura"],
        condition_on_previous_text=asr["condicionar_texto_anterior"], vad_filter=True,
        vad_parameters={"threshold": asr["vad_limiar"], "min_silence_duration_ms": asr["vad_silencio_ms"],
                        "speech_pad_ms": asr["vad_padding_ms"]})
    return "".join(s.text for s in segments).strip()
def split_position(samples, approximate, rate, config):
    center = int(approximate * rate)
    window = int(rate * config['janela_silencio_ms'] / 1000)
    radius = int(rate * config['busca_corte_ms'] / 1000)
    step = max(1, int(rate * config['passo_busca_ms'] / 1000))
    candidates = range(max(window,center-radius), min(len(samples)-window,center+radius)+1, step)
    if not candidates:
        return None
    rms, _, pos = min((float(np.sqrt(np.mean(samples[p-window:p+window]**2))),abs(center-p),p) for p in candidates)
    return pos if rms < config['rms_maximo_corte_pcm16'] else None


def prepare(source, dest, model_path, profile):
    asr, audio, selection = (profile[key] for key in ("asr", "audio", "curadoria"))
    manifest = read_json(source / "manifest.json")
    require(manifest.get("vad_threshold") == asr["vad_limiar"], "VAD da entrada histórica")
    selected = set(selection["origens"])
    holdout = set(selection["origens_validacao"])
    require(selected <= {row["number"] for row in manifest["records"]}, "origens disponíveis")
    model = WhisperModel(str(model_path), device=asr["dispositivo"], compute_type=asr["precisao"],
                         cpu_threads=asr["threads"], local_files_only=True)
    dest.mkdir()
    (dest / "wavs").mkdir()
    rows = []
    for record in manifest["records"]:
        number = record["number"]
        if number not in selected:
            continue
        path = source / record["audio"]
        require(sha256(path) == record["wav_sha256"], record["audio"])
        with wave.open(str(path), "rb") as wav:
            rate = wav.getframerate()
            require((rate, wav.getnchannels(), wav.getsampwidth()) == (audio["taxa_hz"], 1, 2), record["audio"])
            samples = np.frombuffer(wav.readframes(wav.getnframes()), dtype="<i2").astype(np.float32)
        segments = record["asr_segments_seconds"]
        cuts = [(0,0)]
        for i,(left,right) in enumerate(zip(segments, segments[1:]),1):
            if not left["text"].rstrip().endswith((".", "!", "?")) or not right["text"].lstrip()[0].isupper():
                continue
            pos = split_position(samples, (left["end"] + right["start"])/2, rate, audio)
            if pos is not None and pos - cuts[-1][1] > rate * audio['duracao_minima_segundos'] and len(samples)-pos > rate * audio['duracao_minima_segundos']:
                cuts.append((i,pos))
        cuts.append((len(segments),len(samples)))
        for part,((left,start),(right,end)) in enumerate(zip(cuts,cuts[1:]),1):
            original_text = "".join(s["text"] for s in segments[left:right]).strip()
            text = re.sub(r"\bnota 10\b", "nota dez", original_text)
            name = f"panda_{number:02d}_{part:02d}.wav"
            out = dest/"wavs"/name
            clip = samples[start:end].copy()
            fade = int(rate * audio['fade_ms'] / 1000)
            if fade and start > 0:
                clip[:fade] *= np.linspace(0,1,fade)
            if fade and end < len(samples):
                clip[-fade:] *= np.linspace(1,0,fade)
            with wave.open(str(out), "wb") as wav:
                wav.setparams((1,2,rate,0,"NONE","not compressed"))
                wav.writeframes(clip.astype("<i2").tobytes())
            independent = recognize(out, model, asr)
            agreement = similarity(text, independent.replace("nota 10", "nota dez"))
            minimum = selection["concordancia_por_origem"].get(str(number), selection["concordancia_minima"])
            status = ("validation" if number in holdout else "train") if agreement >= minimum else "review"
            review = selection["revisoes"].get(name, {})
            if review.get("destino") == "review":
                status = "review"
            text = review.get("texto", text)
            rows.append(dict(source=number,file=name,start_seconds=start/rate,end_seconds=end/rate,
                             seconds=(end-start)/rate,split=status,text=text,first_asr=original_text,second_asr=independent,
                             agreement=agreement, review_note=review.get("motivo"), source_script=record["script_reference"],sha256=sha256(out)))
    for subset in ["train","validation","review"]:
        with (dest/f"{subset}.csv").open("w",encoding="utf-8",newline="") as f:
            csv.writer(f, delimiter="|", lineterminator="\n").writerows(
                (r["file"], r["text"]) for r in rows if r["split"] == subset)
    require(selection["revisoes"].keys() <= {row["file"] for row in rows}, "revisões sem trecho correspondente")
    output = {"versao_contrato": VERSION, "tipo": "dataset-voz", "vad_threshold": asr["vad_limiar"],
              "held_out_source_recordings": sorted(holdout), "sample_rate": audio["taxa_hz"],
              "records": rows}
    (dest / "manifest.json").write_text(json.dumps(output, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    read_dataset(dest)
