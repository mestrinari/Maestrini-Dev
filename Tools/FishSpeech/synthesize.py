"""Synthesize PCM WAV on stdout with a local Fish Speech runtime."""

import contextlib
import hashlib
import io
import json
import os
import queue
import re
import struct
import sys
import threading
import time
import traceback
import wave
from collections import OrderedDict
from pathlib import Path

MAX_TEXT_CHARS = 6000
CPU_THREADS = 24
CODEC_FILE = "firefly-gan-vq-fsq-8x1024-21hz-generator.pth"
S2_WEIGHT_FILES = ("model-00001-of-00002.safetensors", "model-00002-of-00002.safetensors")
RAM_RESERVE_BYTES = 6 * 1024**3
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
    if audio.stat().st_size > 32 * 1024**2:
        raise ValueError("A referência do Fish deve ter até 32 MiB.")
    with transcript.open(encoding="utf-8-sig") as source:
        prompt = source.read(501).strip()
    if not 0 < len(prompt) <= 500:
        raise ValueError("A transcrição da referência deve ter de 1 a 500 caracteres.")
    with wave.open(str(audio), "rb") as wav:
        if not 1 <= wav.getnframes() / wav.getframerate() <= 30:
            raise ValueError("A referência deve durar de 1 a 30 segundos.")
    return audio, prompt


def initialize_worker(repo, checkpoint, s2, gpu_codec):
    sys.dont_write_bytecode = True
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1")
    if not gpu_codec:
        os.environ["CUDA_VISIBLE_DEVICES"] = ""
    if not (repo / "fish_speech").is_dir():
        raise FileNotFoundError("O código local do Fish Speech está indisponível.")
    required = (
        ("codec.pth", "tokenizer.json", "model.safetensors.index.json", *S2_WEIGHT_FILES)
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


def synthesize(repo, checkpoint, audio, prompt, text, s2=False, gpu_codec=False):
    initialize_worker(repo, checkpoint, s2, gpu_codec)
    import torch

    if s2:
        return FishS2(checkpoint, gpu_codec).synthesize(audio, prompt, text)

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


def preload_weights(paths, available_bytes):
    size = sum(path.stat().st_size for path in paths)
    if available_bytes < size + RAM_RESERVE_BYTES:
        return 0

    buffer = bytearray(8 * 1024**2)
    for path in paths:
        print(f"Fish S2: lendo pesos {path.name} para o cache de memória.", file=sys.stderr, flush=True)
        with path.open("rb", buffering=0) as weights:
            while weights.readinto(buffer):
                pass
        print(f"Fish S2: leitura concluída de {path.name}.", file=sys.stderr, flush=True)
    return size


def available_ram():
    with Path("/proc/meminfo").open() as info:
        for line in info:
            if line.startswith("MemAvailable:"):
                return int(line.split()[1]) * 1024
    return 0


def run_codec(codec, operation, device):
    if device == "cuda":
        try:
            codec.to("cuda")
            return operation("cuda"), "cuda"
        except RuntimeError:
            print("Fish S2: codec GPU falhou; usando CPU.", file=sys.stderr)
            codec.to("cpu")
    return operation("cpu"), "cpu"


class FishS2:
    def __init__(self, checkpoint, gpu_codec):
        import torch
        from fish_speech.models.dac.inference import load_model as load_codec
        from fish_speech.models.text2semantic.llama import DualARTransformer

        self.codec_device = "cuda" if gpu_codec and torch.cuda.is_available() else "cpu"
        self.references = ReferenceTokens()
        if gpu_codec and self.codec_device == "cpu":
            print("Fish S2: GPU indisponível no PyTorch do WSL; usando CPU.", file=sys.stderr)
        torch.manual_seed(42)
        with torch.inference_mode():
            self.codec = load_codec("modded_dac_vq", checkpoint / "codec.pth", "cpu")
            if (checkpoint / ".verified").is_file():
                print("Fish S2: carregando pesos diretamente do cache Linux.", file=sys.stderr)
            else:
                warmed = preload_weights([checkpoint / name for name in S2_WEIGHT_FILES], available_ram())
                print(f"Fish S2: pré-leitura de pesos em RAM: {warmed // 1024**2} MiB.", file=sys.stderr)
            # Avoid a full float32 copy and the 1 GiB causal mask of the default context.
            previous_dtype = torch.get_default_dtype()
            try:
                torch.set_default_dtype(torch.bfloat16)
                self.model = DualARTransformer.from_pretrained(checkpoint, load_weights=True, max_length=4096)
            finally:
                torch.set_default_dtype(previous_dtype)
            self.model.to(device="cpu", dtype=torch.bfloat16).eval()

    def synthesize(self, audio, prompt, text):
        import torch
        from fish_speech.models.text2semantic.inference import (
            decode_one_token_ar, decode_to_audio, encode_audio, generate_long,
        )

        torch.manual_seed(42)
        with torch.inference_mode():
            reference_tokens, self.codec_device = self.references.get(
                audio, prompt, self.codec_device,
                lambda: run_codec(self.codec, lambda target: encode_audio(audio, self.codec, target), self.codec_device),
            )
            # Each call supplies its own prompt. The causal mask excludes old cache positions.
            responses = generate_long(
                model=self.model, device="cpu", decode_one_token=decode_one_token_ar, text=text,
                prompt_text=[prompt], prompt_tokens=[reference_tokens], max_new_tokens=1024,
            )
            codes = [response.codes for response in responses if response.action == "sample"]
            if not codes:
                raise ValueError("O Fish Speech S2 Pro não gerou áudio.")
            indices = torch.cat(codes, dim=1)
            samples, self.codec_device = run_codec(
                self.codec, lambda target: decode_to_audio(indices.to(target), self.codec), self.codec_device
            )
            print(f"Fish S2: codec {self.codec_device.upper()}; geração CPU.", file=sys.stderr)
            return self.codec.sample_rate, pcm16(samples.cpu())


class ReferenceTokens:
    # Model and codec weights are fixed for the lifetime of this worker.
    def __init__(self, capacity=8):
        self.capacity = capacity
        self.entries = OrderedDict()

    @staticmethod
    def fingerprint(audio):
        with audio.open("rb") as stream:
            return hashlib.file_digest(stream, "sha256").digest()

    def get(self, audio, prompt, device, encode):
        digest = self.fingerprint(audio)
        key = (digest, prompt, device)
        if key in self.entries:
            self.entries.move_to_end(key)
            print("Fish S2: referência codificada reutilizada.", file=sys.stderr, flush=True)
            return self.entries[key], device

        tokens, actual_device = encode()
        tokens = tokens.detach().to(device="cpu", copy=True)
        if tokens.numel() * tokens.element_size() <= 1024 * 1024 and digest == self.fingerprint(audio):
            actual_key = (digest, prompt, actual_device)
            self.entries[actual_key] = tokens
            self.entries.move_to_end(actual_key)
            if len(self.entries) > self.capacity:
                self.entries.popitem(last=False)
        print(f"Fish S2: referência codificada ({actual_device}).", file=sys.stderr, flush=True)
        return tokens, actual_device


def pcm16(samples):
    import torch

    if not torch.isfinite(samples).all() or samples.numel() == 0:
        raise ValueError("O Fish Speech gerou áudio inválido.")
    return samples.float().flatten().clamp(-1, 1).mul(32767).round().numpy().astype("<i2").tobytes()


def validate_text(text):
    text = text.strip()
    if not 0 < len(text) <= MAX_TEXT_CHARS:
        raise ValueError(f"O texto deve ter de 1 a {MAX_TEXT_CHARS} caracteres.")
    return text


def write_wave(output, sample_rate, pcm):
    with wave.open(output, "wb") as wav:
        wav.setparams((1, 2, sample_rate, len(pcm) // 2, "NONE", "not compressed"))
        wav.writeframes(pcm)


def read_requests(requests):
    # EOF also stops an ongoing inference if the app closes or cancels the request.
    while True:
        line = sys.stdin.buffer.readline(128 * 1024 + 1)
        if not line:
            os._exit(0)
        if len(line) > 128 * 1024:
            while line and not line.endswith(b"\n"):
                line = sys.stdin.buffer.readline(128 * 1024 + 1)
            requests.put(None)
            continue
        requests.put(line)


def report_resources():
    previous_cpu = time.process_time()
    previous_time = time.monotonic()
    while True:
        time.sleep(5)
        now = time.monotonic()
        cpu = time.process_time()
        usage = (cpu - previous_cpu) / (now - previous_time) * 100
        previous_cpu, previous_time = cpu, now
        try:
            status = Path("/proc/self/status").read_text()
            rss = next(line.split()[1] for line in status.splitlines() if line.startswith("VmRSS:"))
            available = available_ram() / 1024**3
            capacity = len(os.sched_getaffinity(0))
            print(f"Fish S2 · CPU {usage / capacity:.1f}% de {capacity} CPUs lógicas ({usage:.0f}% de um núcleo) · "
                  f"RAM residente {int(rss) / 1024:.0f} MiB · WSL disponível estimado {available:.1f} GiB",
                  file=sys.stderr, flush=True)
        except (OSError, StopIteration, ValueError):
            pass


def serve_s2(repo, checkpoint, references, gpu_codec):
    requests = queue.Queue(1)
    output = sys.stdout.buffer
    threading.Thread(target=read_requests, args=(requests,), daemon=True).start()
    with contextlib.redirect_stdout(sys.stderr):
        default_checkpoint = Path("/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/checkpoints/s2-pro")
        local_checkpoint = Path.home() / "AI-LAB/experimentos/panda-fish-local/s2-pro-cache"
        if checkpoint == default_checkpoint and (local_checkpoint / ".verified").is_file():
            checkpoint = local_checkpoint
            print("Fish S2: carregando os pesos verificados no disco Linux do WSL.", file=sys.stderr)
        initialize_worker(repo, checkpoint, True, gpu_codec)
        threading.Thread(target=report_resources, daemon=True).start()
        runtime = FishS2(checkpoint, gpu_codec)
        print("Fish S2: modelo pronto para reutilização.", file=sys.stderr)
        while True:
            line = requests.get()
            try:
                if line is None:
                    raise ValueError("Requisição acima do limite.")
                request = json.loads(line)
                text = validate_text(request["text"])
            except (ValueError, KeyError, TypeError):
                output.write(struct.pack("<i", -1))
                output.flush()
                continue
            try:
                audio, prompt = load_reference(references, request["voice"])
            except (ValueError, KeyError, TypeError, OSError, wave.Error, EOFError) as error:
                print(f"Fish S2: referência inválida: {error}", file=sys.stderr, flush=True)
                output.write(struct.pack("<i", -2))
                output.flush()
                continue
            sample_rate, pcm = runtime.synthesize(audio, prompt, text)
            wav = io.BytesIO()
            write_wave(wav, sample_rate, pcm)
            output.write(struct.pack("<I", wav.tell()))
            output.write(wav.getbuffer())
            output.flush()


def main():
    repo, checkpoint, references, voice, *mode = sys.argv[1:]
    if mode in (["s2", "--resident"], ["s2", "--gpu-codec", "--resident"]):
        try:
            serve_s2(Path(repo), Path(checkpoint), Path(references), "--gpu-codec" in mode)
        except Exception:
            traceback.print_exc()
            sys.stderr.flush()
            os._exit(1)
        return
    report_prompt = mode == ["--report-prompt"]
    if not report_prompt and mode not in ([], ["s2"], ["s2", "--gpu-codec"]):
        raise ValueError("Versão Fish inválida.")
    s2 = "s2" in mode
    text = validate_text(sys.stdin.buffer.read(MAX_TEXT_CHARS * 4 + 1).decode("utf-8"))
    if not s2:
        text = strip_fish_cues(text)
    if not text:
        raise ValueError("Inclua uma frase para o Fish Speech ler.")
    audio, prompt = load_reference(Path(references), voice)
    with contextlib.redirect_stdout(sys.stderr):
        sample_rate, pcm = synthesize(Path(repo), Path(checkpoint), audio, prompt, text, s2, "--gpu-codec" in mode)
    write_wave(sys.stdout.buffer, sample_rate, pcm)
    if report_prompt:
        # Keep the WAV header unchanged and append the actual prompt for the desktop adapter.
        encoded = text.encode("utf-8")
        sys.stdout.buffer.write(encoded)
        sys.stdout.buffer.write(struct.pack("<I", len(encoded)))


if __name__ == "__main__":
    main()
