import importlib.util
import io
import json
import struct
import sys
import tempfile
import unittest
import wave
from pathlib import Path
from unittest.mock import Mock, call, patch

WORKER = Path(__file__).resolve().parents[2] / "Tools/FishSpeech/synthesize.py"
SPEC = importlib.util.spec_from_file_location("panda_fish_speech", WORKER)
fish = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(fish)


class FishReferenceTests(unittest.TestCase):
    def test_local_runtime_omits_fish_cues_but_keeps_literal_brackets(self):
        self.assertEqual(
            fish.strip_fish_cues("[ HAPPY ][slightly sad]Olá, Panda. Veja [Anexo 2]."),
            "Olá, Panda. Veja [Anexo 2].",
        )
        self.assertEqual(fish.strip_fish_cues("[warm and happy][whispering]"), "")
        self.assertEqual(fish.strip_fish_cues("Oi[sad]Panda"), "Oi Panda")

    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.root = Path(root.name)
        self.profile = self.root / "Panda - Acolhimento"
        self.profile.mkdir()
        self.audio = self.profile / "reference.wav"
        self.transcript = self.profile / "reference.lab"

    def write_wave(self, seconds):
        with wave.open(str(self.audio), "wb") as audio:
            audio.setparams((1, 2, 8000, 0, "NONE", "not compressed"))
            audio.writeframes(b"\x00\x01" * 8000 * seconds)

    def test_reference_returns_the_paired_utf8_transcript(self):
        self.write_wave(2)
        self.transcript.write_text("Olá, vamos em frente.\n", encoding="utf-8-sig")
        self.assertEqual(
            fish.load_reference(self.root, self.profile.name), (self.audio, "Olá, vamos em frente.")
        )

    def test_reference_requires_both_files(self):
        self.write_wave(2)
        with self.assertRaises(FileNotFoundError):
            fish.load_reference(self.root, self.profile.name)

    def test_s2_sends_emotion_cues_to_model(self):
        self.write_wave(2)
        self.transcript.write_text("Olá.", encoding="utf-8")
        for mode, expected in (([], "Olá!"), (["s2"], "[sad] Olá!"), (["s2", "--gpu-codec"], "[sad] Olá!")):
            with (
                self.subTest(mode=mode),
                patch.object(sys, "argv", ["worker", "repo", "checkpoint", str(self.root), self.profile.name, *mode]),
                patch.object(sys, "stdin", io.TextIOWrapper(io.BytesIO("[sad] Olá!".encode()))),
                patch.object(sys, "stdout", io.TextIOWrapper(io.BytesIO())),
                patch.object(fish, "synthesize", return_value=(8000, b"\x00\x01")) as synthesize,
            ):
                fish.main()
                self.assertEqual(synthesize.call_args.args[-3:], (expected, bool(mode), "--gpu-codec" in mode))

    def test_codec_tries_gpu_then_retries_on_cpu(self):
        codec = Mock()
        convert = Mock(side_effect=[RuntimeError("sem VRAM"), "áudio"])
        with patch.object(sys, "stderr", io.StringIO()):
            self.assertEqual(fish.run_codec(codec, convert, "cuda"), ("áudio", "cpu"))
        self.assertEqual(codec.to.call_args_list, [call("cuda"), call("cpu")])
        self.assertEqual(convert.call_args_list, [call("cuda"), call("cpu")])

    def test_fish_15_reports_actual_prompt_without_modifying_wav(self):
        self.write_wave(2)
        self.transcript.write_text("Olá.", encoding="utf-8")
        output = io.BytesIO()
        with (
            patch.object(sys, "argv", ["worker", "repo", "checkpoint", str(self.root), self.profile.name, "--report-prompt"]),
            patch.object(sys, "stdin", Mock(buffer=io.BytesIO("[sad] Olá!".encode()))),
            patch.object(sys, "stdout", Mock(buffer=output)),
            patch.object(fish, "synthesize", return_value=(8000, b"\x00\x01")) as synthesize,
        ):
            fish.main()
        data = output.getvalue()
        size, = struct.unpack("<I", data[-4:])
        self.assertEqual(data[-size - 4:-4].decode(), "Olá!")
        self.assertEqual(synthesize.call_args.args[-3:], ("Olá!", False, False))
        with wave.open(io.BytesIO(data[:-size - 4]), "rb") as wav:
            self.assertEqual(wav.readframes(1), b"\x00\x01")

    def test_preload_reads_weights_only_with_ram_reserve(self):
        weights = self.root / "pesos"
        weights.write_bytes(b"teste")
        self.assertEqual(fish.preload_weights([weights], fish.RAM_RESERVE_BYTES), 0)
        self.assertEqual(fish.preload_weights([weights], fish.RAM_RESERVE_BYTES + 5), 5)

    def test_resident_worker_loads_once_and_returns_two_framed_waves(self):
        self.write_wave(2)
        self.transcript.write_text("Olá.", encoding="utf-8")
        requests = [
            json.dumps({"voice": self.profile.name, "text": f"[{emotion}] Olá!"}).encode()
            for emotion in ("sad", "happy")
        ]
        requests.insert(1, json.dumps({"voice": self.profile.name, "text": "a" * 6001}).encode())
        requests.insert(2, json.dumps({"voice": "ausente", "text": "Olá!"}).encode())
        output = io.BytesIO()
        with (
            patch.object(sys, "stdout", Mock(buffer=output)),
            patch.object(sys, "stderr", io.StringIO()),
            patch.object(fish.threading, "Thread"),
            patch.object(fish.queue, "Queue") as queue,
            patch.object(fish, "initialize_worker"),
            patch.object(fish, "FishS2") as engine,
        ):
            queue.return_value.get.side_effect = requests
            engine.return_value.synthesize.return_value = (8000, b"\x00\x01")
            with self.assertRaises(StopIteration):
                fish.serve_s2(self.root, self.root, self.root, False)
            engine.assert_called_once()
            self.assertEqual(engine.return_value.synthesize.call_args_list, [
                call(self.audio, "Olá.", "[sad] Olá!"),
                call(self.audio, "Olá.", "[happy] Olá!"),
            ])
        output.seek(0)
        for index in range(len(requests)):
            if index in (1, 2):
                self.assertEqual(struct.unpack("<i", output.read(4)), (-index,))
                continue
            size, = struct.unpack("<I", output.read(4))
            with wave.open(io.BytesIO(output.read(size)), "rb") as wav:
                self.assertEqual(wav.readframes(1), b"\x00\x01")
        self.assertEqual(output.read(), b"")

    def test_reference_token_cache_checks_content_prompt_device_and_capacity(self):
        self.audio.write_bytes(b"wave1")
        cache = fish.ReferenceTokens(capacity=2)
        tokens = Mock()
        tokens.detach.return_value.to.return_value = tokens
        tokens.numel.return_value = 10
        tokens.element_size.return_value = 8
        gpu = Mock(return_value=(tokens, "cpu"))  # Effective device after fallback.
        cpu = Mock(return_value=(tokens, "cpu"))
        with patch.object(sys, "stderr", io.StringIO()):
            cache.get(self.audio, "Olá.", "cuda", gpu)
            cache.get(self.audio, "Olá.", "cpu", cpu)
            cpu.assert_not_called()
            self.audio.write_bytes(b"wave2")
            cache.get(self.audio, "Olá.", "cpu", cpu)
            cache.get(self.audio, "Oi.", "cpu", cpu)
            cache.get(self.audio, "Olá.", "cpu", cpu)
            self.assertEqual(cpu.call_count, 2)
            self.audio.write_bytes(b"wave1")
            cache.get(self.audio, "Olá.", "cpu", cpu)
            self.assertEqual(cpu.call_count, 3)

    def test_reference_rejects_invalid_names(self):
        for name in ("../Panda", "Panda ", "Panda\n"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                fish.load_reference(self.root, name)

    def test_reference_rejects_short_audio_and_empty_transcript(self):
        self.write_wave(0)
        self.transcript.write_text("Olá.", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "30 segundos"):
            fish.load_reference(self.root, self.profile.name)
        self.write_wave(2)
        self.transcript.write_text("   ", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "500 caracteres"):
            fish.load_reference(self.root, self.profile.name)
