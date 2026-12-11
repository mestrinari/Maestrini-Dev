import csv
from pathlib import Path
import shutil
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch
import wave


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools/PandaVoice"))
import dataset_builder
from contracts import DEFAULT_PROFILE, load_profile, read_dataset, read_json, sha256
from training import train


class DatasetBuilderTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.segments = self.root / "segments"
        (self.segments / "wavs").mkdir(parents=True)
        self.output = self.root / "output"
        self.output.mkdir()
        self.curation = self.root / "curation"
        self.curation.mkdir()
        self.profile = load_profile(DEFAULT_PROFILE)

    def fixture(self, statuses, recording_ids):
        original_rows, decisions, origins, hashes = [], [], [], {}
        for index, (status, recording) in enumerate(zip(statuses, recording_ids, strict=True), 1):
            name = f"wavs/original_{index:02d}_01.wav"
            path = self.segments / name
            with wave.open(str(path), "wb") as stream:
                stream.setparams((1, 2, 16000, 0, "NONE", "not compressed"))
                stream.writeframes(struct.pack("<h", index * 40) * 3200)
            digest = sha256(path)
            hashes[name] = digest
            origin = f"originais/{index}.wav"
            base = {"trecho": name, "origem": origin, "sha256_wav": digest}
            original_rows.append({**base, "status": "revisao"})
            text = f"Trecho {index} aprovado." if status == "aprovado" else None
            review = {"trecho": name, "sha256_wav": digest, "escuta_confirmada": True,
                      "acao": "confirmar", "texto": text} if text else None
            decisions.append({**base, "status": status, "status_anterior": "revisao",
                              "texto_treino": text, "curadoria": review})
            origins.append({"arquivo": origin, "sha256_origem": f"{recording:064x}", "taxa_hz": 16000,
                            "trechos": [{"arquivo": name, "sha256": digest, "inicio_amostra": 0, "fim_amostra": 3200}]})
        gate = {"configuracao": {}, "trechos": original_rows}
        curation = {"configuracao": {}, "trechos": decisions}
        dataset_builder.write_json(self.segments / "segmentacao.json", {"originais": origins})
        dataset_builder.write_json(self.segments / "execucao.json", {"artefatos": hashes})
        dataset_builder.write_json(self.curation / "curadoria.json", curation)
        return gate, curation

    def build(self, gate, curation):
        with (
            patch.object(dataset_builder, "load_gate", return_value=(gate, {"segmentacao": self.segments}, "gate")),
            patch.object(dataset_builder, "read_curation", return_value=curation),
        ):
            return dataset_builder.run(self.root, self.curation, self.output, self.profile)

    def test_zero_approved_writes_only_manifest_and_training_blocks_early(self):
        gate, curation = self.fixture(["revisao", "rejeitado"], [1, 2])
        result = self.build(gate, curation)
        directory = self.output / "dataset"
        manifest = read_json(directory / "manifest.json")
        self.assertEqual(result["status_dataset"], "sem_aprovados")
        self.assertEqual(manifest["versao_contrato"], 2)
        self.assertEqual(manifest["records"], [])
        self.assertEqual({p.name for p in directory.iterdir()}, {"manifest.json"})
        self.assertEqual({v["trechos"] for v in manifest["particoes"].values()}, {0})
        with self.assertRaisesRegex(ValueError, "sem_aprovados"):
            train(directory, self.root / "missing.ckpt", self.root / "training", self.profile)

    def test_two_recordings_do_not_create_empty_held_out_splits(self):
        gate, curated = self.fixture(["aprovado"] * 3, [1, 1, 2])
        result = self.build(gate, curated)
        self.assertEqual(result["status_dataset"], "origens_insuficientes")
        self.assertEqual(result["gravacoes_aprovadas"], 2)
        self.assertFalse((self.output / "dataset/wavs").exists())

    def test_unverified_manual_approval_is_rejected(self):
        gate, curated = self.fixture(["aprovado"], [1])
        curated["trechos"][0]["curadoria"]["escuta_confirmada"] = False
        with self.assertRaisesRegex(ValueError, "aprovação após escuta"):
            self.build(gate, curated)

    def test_group_assignment_is_reproducible_and_nonempty(self):
        config = self.profile["dataset"]
        first = dataset_builder.grouped_split(["a", "b", "c", "a", "d", "e", "f"], config)
        second = dataset_builder.grouped_split(["f", "e", "d", "c", "b", "a"], config)
        self.assertEqual(first, second)
        self.assertEqual(set(first.values()), set(dataset_builder.SPLITS))
        self.assertEqual(sorted(first.values()).count("train"), 4)

    @unittest.skipUnless(shutil.which("ffmpeg"), "A materialização de WAV requer FFmpeg.")
    def test_only_approved_pcm_exported_and_same_recording_never_leaks(self):
        gate, curated = self.fixture(["aprovado"] * 4 + ["revisao", "rejeitado"], [1, 1, 2, 3, 4, 5])
        first = self.build(gate, curated)
        directory = self.output / "dataset"
        manifest = read_dataset(directory)
        self.assertEqual(len(manifest["records"]), 4)
        self.assertEqual(manifest["records"][0]["split"], manifest["records"][1]["split"])
        self.assertEqual(set(row["split"] for row in manifest["records"]), set(dataset_builder.SPLITS))
        for split in dataset_builder.SPLITS:
            with (directory / f"{split}.csv").open(encoding="utf-8", newline="") as stream:
                actual = list(csv.reader(stream, delimiter="|"))
            expected = [[r["file"], r["text"]] for r in manifest["records"] if r["split"] == split]
            self.assertEqual(actual, expected)
        for row in manifest["records"]:
            with wave.open(str(directory / "wavs" / row["file"]), "rb") as clip:
                self.assertEqual((clip.getframerate(), clip.getnchannels(), clip.getsampwidth()), (22050, 1, 2))
        self.output = self.root / "repeat"
        self.output.mkdir()
        self.assertEqual(first["versao_dataset"], self.build(gate, curated)["versao_dataset"])
        bad = manifest["records"][0]
        bad["split"] = next(split for split in dataset_builder.SPLITS if split != bad["split"])
        manifest["versao_dataset"] = dataset_builder.dataset_id(manifest)
        with self.assertRaisesRegex(ValueError, "gravação em mais"):
            dataset_builder.validate_dataset(directory, manifest)

    def test_modified_wav_aborts_without_publishing_partial_dataset(self):
        gate, curated = self.fixture(["aprovado"] * 3, [1, 2, 3])
        (self.segments / "wavs/original_02_01.wav").write_bytes(b"alterado")
        with self.assertRaisesRegex(ValueError, "WAV aprovado íntegro"):
            self.build(gate, curated)
        self.assertEqual(list(self.output.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
