import importlib.util
import tempfile
import unittest
import wave
from pathlib import Path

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
