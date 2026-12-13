"""Synthesize PCM WAV on stdout with a local Fish Speech runtime."""

import contextlib
import os
import re
import sys
import wave
from pathlib import Path

MAX_TEXT_CHARS = 6000
CPU_THREADS = 24
CODEC_FILE = "firefly-gan-vq-fsq-8x1024-21hz-generator.pth"
FISH_CUES = frozenset("""
happy|sad|angry|excited|calm|nervous|confident|surprised|satisfied|delighted|scared|worried|upset|
frustrated|depressed|empathetic|embarrassed|disgusted|moved|proud|relaxed|grateful|curious|sarcastic|
disdainful|unhappy|anxious|hysterical|indifferent|uncertain|doubtful|confused|disappointed|regretful|
guilty|ashamed|jealous|envious|hopeful|optimistic|pessimistic|nostalgic|lonely|bored|contemptuous|
sympathetic|compassionate|determined|resigned|relieved|warm|in a hurry tone|shouting|screaming|
whispering|soft tone|emphasis|laughing|chuckling|sobbing|crying loudly|sighing|groaning|panting|
gasping|yawning|snoring|clear throat|audience laughing|background laughter|crowd laughing|
break|long-break
""".replace("\n", "").split("|"))
INLINE_CUE = re.compile(r"\[([^\[\]\r\n]{1,100})\]")
INTENSITY = re.compile(r"^(?:slightly|very|extremely) ")


def strip_fish_cues(text):
    def replace(match):
        cue = " ".join(match[1].lower().split())
        parts = cue.split(" and ")
        if all(INTENSITY.sub("", part).removesuffix(" tone") in FISH_CUES or part in FISH_CUES for part in parts):
            return " "
        return match[0]

    return INLINE_CUE.sub(replace, text).strip()


def load_reference(root, voice):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9 _-]{0,79}", voice) or voice != voice.rstrip():
        raise ValueError("Nome de voz Fish inválido.")
    profile = root / voice
    audio = profile / "reference.wav"
    transcript = profile / "reference.lab"
    if not audio.is_file() or not transcript.is_file():
        raise FileNotFoundError(f"A voz {voice} precisa de reference.wav e reference.lab.")
    with transcript.open(encoding="utf-8-sig") as source:
        prompt = source.read(501).strip()
    if not 0 < len(prompt) <= 500:
        raise ValueError("A transcrição da referência deve ter de 1 a 500 caracteres.")
    with wave.open(str(audio), "rb") as wav:
        if not 1 <= wav.getnframes() / wav.getframerate() <= 30:
            raise ValueError("A referência deve durar de 1 a 30 segundos.")
    return audio, prompt


def synthesize(repo, checkpoint, audio, prompt, text, s2=False):
    sys.dont_write_bytecode = True
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", CUDA_VISIBLE_DEVICES="")
    if not (repo / "fish_speech").is_dir():
        raise FileNotFoundError("O código local do Fish Speech está indisponível.")
    required = (
        ("codec.pth", "tokenizer.json", "model.safetensors.index.json",
         "model-00001-of-00002.safetensors", "model-00002-of-00002.safetensors")
        if s2 else ("model.pth", "tokenizer.tiktoken", "special_tokens.json", CODEC_FILE)
    )
    for name in ("config.json", *required):
        if not (checkpoint / name).is_file():
            raise FileNotFoundError(f"Falta o arquivo local do Fish Speech: {name}.")
    sys.path.insert(0, str(repo))

    import torch
    torch.set_num_threads(len(os.sched_getaffinity(0)))
    torch.set_num_interop_threads(1)
    print(f"Fish Speech CPU threads: {torch.get_num_threads()}", file=sys.stderr)
    if s2:
        torch.manual_seed(42)
        return synthesize_s2(checkpoint, audio, prompt, text)

    import torchaudio
    from fish_speech.models.text2semantic.inference import generate_long, load_model
    from fish_speech.models.vqgan.inference import load_model as load_codec

    torch.manual_seed(42)
    device = "cpu"
    with torch.inference_mode():
        codec = load_codec("firefly_gan_vq", checkpoint / CODEC_FILE, device)
        sample_rate = codec.spec_transform.sample_rate
        samples, original_rate = torchaudio.load(str(audio))
        samples = torchaudio.functional.resample(samples.mean(0, keepdim=True), original_rate, sample_rate)
        if not torch.isfinite(samples).all() or samples.abs().max() < 0.0001:
            raise ValueError("A referência está silenciosa ou contém amostras inválidas.")
        reference_tokens = codec.encode(samples[None], torch.tensor([samples.shape[-1]]))[0][0]

        model, decode_token = load_model(checkpoint, device, torch.bfloat16, compile=False)
        with torch.device(device):
            model.setup_caches(
                max_batch_size=1, max_seq_len=model.config.max_seq_len, dtype=next(model.parameters()).dtype
            )
        responses = generate_long(
            model=model, device=device, decode_one_token=decode_token, text=text,
            prompt_text=prompt, prompt_tokens=reference_tokens, chunk_length=150,
        )
        codes = [response.codes for response in responses if response.action == "sample"]
        if not codes:
            raise ValueError("O Fish Speech não gerou áudio.")
        indices = torch.cat(codes, dim=1)
        samples, _ = codec.decode(indices=indices[None], feature_lengths=torch.tensor([indices.shape[1]]))
        return sample_rate, pcm16(samples)


def synthesize_s2(checkpoint, audio, prompt, text):
    import torch
    from fish_speech.models.dac.inference import load_model as load_codec
    from fish_speech.models.text2semantic.inference import decode_one_token_ar, decode_to_audio, encode_audio, generate_long
    from fish_speech.models.text2semantic.llama import DualARTransformer

    device = "cpu"
    with torch.inference_mode():
        codec = load_codec("modded_dac_vq", checkpoint / "codec.pth", device)
        reference_tokens = encode_audio(audio, codec, device)
        # Avoid allocating a full float32 copy while the model is constructed.
        previous_dtype = torch.get_default_dtype()
        try:
            torch.set_default_dtype(torch.bfloat16)
            # The 32K default creates a 1 GiB causal mask before allocating the cache.
            model = DualARTransformer.from_pretrained(checkpoint, load_weights=True, max_length=4096)
        finally:
            torch.set_default_dtype(previous_dtype)
        model.to(device=device, dtype=torch.bfloat16).eval()

        responses = generate_long(
            model=model, device=device, decode_one_token=decode_one_token_ar, text=text,
            prompt_text=[prompt], prompt_tokens=[reference_tokens], max_new_tokens=1024,
        )
        codes = [response.codes for response in responses if response.action == "sample"]
        if not codes:
            raise ValueError("O Fish Speech S2 Pro não gerou áudio.")
        samples = decode_to_audio(torch.cat(codes, dim=1), codec)
        return codec.sample_rate, pcm16(samples)


def pcm16(samples):
    import torch

    if not torch.isfinite(samples).all() or samples.numel() == 0:
        raise ValueError("O Fish Speech gerou áudio inválido.")
    return samples.float().flatten().clamp(-1, 1).mul(32767).round().numpy().astype("<i2").tobytes()


def main():
    repo, checkpoint, references, voice, *mode = sys.argv[1:]
    if mode not in ([], ["s2"]):
        raise ValueError("Versão Fish inválida.")
    s2 = mode == ["s2"]
    text = sys.stdin.buffer.read(MAX_TEXT_CHARS * 4 + 1).decode("utf-8").strip()
    if not 0 < len(text) <= MAX_TEXT_CHARS:
        raise ValueError(f"O texto deve ter de 1 a {MAX_TEXT_CHARS} caracteres.")
    if not s2:
        text = strip_fish_cues(text)
    if not text:
        raise ValueError("Inclua uma frase para o Fish Speech ler.")
    audio, prompt = load_reference(Path(references), voice)
    with contextlib.redirect_stdout(sys.stderr):
        sample_rate, pcm = synthesize(Path(repo), Path(checkpoint), audio, prompt, text, s2)
    with wave.open(sys.stdout.buffer, "wb") as output:
        output.setparams((1, 2, sample_rate, len(pcm) // 2, "NONE", "not compressed"))
        output.writeframes(pcm)


if __name__ == "__main__":
    main()
