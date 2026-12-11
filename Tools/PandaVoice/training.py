"""Treinamento Piper local e exportação isolada."""

import csv
import functools
import inspect
from pathlib import Path
import runpy
import sys

from contracts import read_dataset, require


def train(dataset, checkpoint, output, profile):
    manifest = read_dataset(dataset)
    import lightning.pytorch as lightning
    import torch
    from piper.train.vits.dataset import VitsDataModule
    from piper.train.vits.lightning import VitsModel
    from torch.utils.data import Subset

    options = profile["treino"]
    sample_rate = profile["audio"]["taxa_hz"]
    require(sample_rate == manifest.get("sample_rate"), "taxa do dataset")
    rows = [(r["file"], r["text"]) for r in manifest["records"] if r["split"] == "train"]
    train_count = len(rows)
    rows.extend((r["file"], r["text"]) for r in manifest["records"] if r["split"] == "validation")
    output.mkdir()
    metadata = output / "metadata.csv"
    with metadata.open("w", encoding="utf-8", newline="") as file:
        csv.writer(file, delimiter="|", lineterminator="\n").writerows(rows)

    torch.set_num_threads(options["threads"])
    torch.set_num_interop_threads(options["threads_interop"])
    lightning.seed_everything(options["seed"])
    base = torch.load(checkpoint, map_location="cpu", weights_only=True, mmap=True)
    accepted = inspect.signature(VitsModel.__init__).parameters
    parameters = {key: value for key, value in base["hyper_parameters"].items() if key in accepted}
    require(parameters.get("sample_rate") == sample_rate and parameters.get("num_speakers") == 1,
            "checkpoint mono-locutor e taxa compatível")
    parameters.update(warmstart_ckpt=None, vocoder_warmstart_ckpt=None, use_mrd=False,
                      mos_metric=None, batch_size=options["batch_size"],
                      learning_rate=options["taxa_aprendizado"],
                      learning_rate_d=options["taxa_aprendizado_discriminador"],
                      lr_decay=options["decaimento"], lr_decay_d=options["decaimento_discriminador"])
    model = VitsModel(**parameters)
    names = model.state_dict().keys()
    model.load_state_dict({key: value for key, value in base["state_dict"].items() if key in names}, strict=True)
    del base

    class GroupedData(VitsDataModule):
        def setup(self, stage):
            super().setup(stage)
            combined = self.train_dataset.dataset
            require([utterance.text for utterance in combined.utts] == [text for _, text in rows],
                    "cache Piper mantém a ordem e a cobertura do manifesto")
            self.train_dataset = Subset(combined, range(train_count))
            self.val_dataset = Subset(combined, range(train_count, len(rows)))

    class BestCheckpoint(lightning.Callback):
        best = float("inf")
        epoch = None

        def on_train_epoch_end(self, trainer, module):
            loss = trainer.callback_metrics.get("val_mel")
            if loss is not None and float(loss) < self.best:
                self.best = float(loss)
                self.epoch = trainer.current_epoch + 1
                trainer.save_checkpoint(output / "best.ckpt", weights_only=True)

    best = BestCheckpoint()
    data = GroupedData(csv_path=metadata, audio_dir=dataset / "wavs", cache_dir=output / "cache",
                       espeak_voice=options["espeak"], config_path=output / "voice.onnx.json",
                       voice_name=options["voz"], sample_rate=sample_rate,
                       batch_size=options["batch_size"], num_workers=0, trim_silence=False,
                       validation_split=0, num_test_examples=0)
    trainer = lightning.Trainer(accelerator="cpu", devices=1, default_root_dir=output,
                                max_epochs=options["epocas"], enable_checkpointing=False,
                                enable_progress_bar=False, logger=False, callbacks=[best],
                                num_sanity_val_steps=0)
    trainer.fit(model, datamodule=data)
    require(best.epoch is not None, "treino sem checkpoint selecionado")
    return {"epoca_selecionada": best.epoch, "val_mel": best.best, "passos": trainer.global_step,
            "hiperparametros_piper": parameters}


def export(checkpoint, output, profile):
    import torch

    torch.set_num_threads(profile["exportacao"]["threads"])
    original_export, original_args = torch.onnx.export, sys.argv
    try:
        torch.onnx.export = functools.partial(original_export, dynamo=False, external_data=False)
        sys.argv = ["piper.train.export_onnx", "--checkpoint", str(checkpoint), "--output-file", str(output)]
        runpy.run_module("piper.train.export_onnx", run_name="__main__")
    finally:
        torch.onnx.export, sys.argv = original_export, original_args
