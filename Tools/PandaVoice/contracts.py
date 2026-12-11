"""Configuração e contratos JSON do pipeline offline."""

import hashlib
import json
from pathlib import Path
import re


VERSION = 1
DEFAULT_PROFILE = Path(__file__).with_name("perfil-v1.json")
CLIP = re.compile(r"panda_\d{2,}_\d{2,}\.wav")


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Campo JSON duplicado: {key}")
        result[key] = value
    return result


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_object)


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def require(condition, field):
    if not condition:
        raise ValueError(f"Campo inválido ou incompatível: {field}")


def fields(value, expected, label):
    require(isinstance(value, dict) and value.keys() == expected.keys(), label)


def numeric(value, minimum, maximum, integer=False):
    return type(value) in ((int,) if integer else (int, float)) and minimum <= value <= maximum


def load_profile(path):
    profile = read_json(path)
    defaults = read_json(DEFAULT_PROFILE)
    # Perfis anteriores recebem os padrões das operações adicionadas.
    if isinstance(profile, dict):
        for section in ("inspecao", "segmentacao", "transcricao", "alinhamento", "prosodia", "emocao", "fonetica", "quality_gate", "dataset", "benchmark"):
            profile.setdefault(section, defaults[section])
    fields(profile, defaults, "perfil")
    require(type(profile["versao_contrato"]) is int and profile["versao_contrato"] == VERSION, "versao_contrato")
    for section in (key for key in defaults if key != "versao_contrato"):
        fields(profile[section], defaults[section], section)

    limits = {
        "audio": {"taxa_hz": (16000, 48000, True), "janela_silencio_ms": (1, 500, True),
                  "busca_corte_ms": (1, 1000, True), "passo_busca_ms": (1, 1000, True),
                  "rms_maximo_corte_pcm16": (1, 32767, True), "duracao_minima_segundos": (0.25, 30),
                  "fade_ms": (0, 100, True)},
        "asr": {"threads": (1, 128, True), "beam_size": (1, 20, True), "temperatura": (0, 1),
                "vad_limiar": (0.01, 1), "vad_silencio_ms": (0, 30000, True), "vad_padding_ms": (0, 5000, True)},
        "treino": {"epocas": (1, 10000, True), "seed": (0, 2**32-1, True), "threads": (1, 128, True),
                   "threads_interop": (1, 128, True), "batch_size": (1, 64, True),
                   "taxa_aprendizado": (1e-8, 1), "taxa_aprendizado_discriminador": (1e-8, 1),
                   "decaimento": (1e-8, 1), "decaimento_discriminador": (1e-8, 1)},
        "exportacao": {"threads": (1, 128, True)},
        "benchmark": {"seed_sintese": (0, 2**32-1, True), "timeout_sintese_segundos": (1, 600, True),
                      "timeout_asr_segundos": (1, 144000, True)},
        "transcricao": {"lacuna_sem_fala_alerta": (0, 1)},
        "alinhamento": {"threads": (1, 128, True), "confianca_minima": (0.01, 1),
                        "confianca_sem_apoio_ctc": (0.01, 1), "duracao_minima_palavra_ms": (1, 250, True)},
        "prosodia": {"threads": (1, 128, True), "f0_min_hz": (30, 400), "f0_max_hz": (100, 1000),
                     "confianca_f0": (0.01, 1), "silencio_dbfs": (-90, -10), "janela_ms": (5, 100, True),
                     "pausa_minima_ms": (20, 1000, True), "cobertura_minima_ritmo": (0.01, 1),
                     "fala_minima_embedding_segundos": (0.5, 20), "limiar_outlier_mad": (1, 10)},
        "emocao": {"threads": (1, 128, True), "janela_maxima_segundos": (2, 9.9),
                   "duracao_minima_segundos": (0.25, 4), "rms_minimo_dbfs": (-90, -20),
                   "escore_minimo": (0.01, 1), "margem_minima": (0, 1),
                   "escore_transicao": (0.01, 1), "fracao_classe_dominante": (0.5, 1),
                   "desvio_estilo": (0.5, 5)},
        "fonetica": {"min_ocorrencias": (1, 10000, True), "min_gravacoes": (1, 10000, True)},
        "quality_gate": {"duracao_minima_revisao_segundos": (0.01, 60),
                         "duracao_maxima_revisao_segundos": (0.01, 600),
                         "cobertura_alinhamento_rejeicao": (0.01, 1), "cobertura_alinhamento_aprovacao": (0.01, 1),
                         "confianca_alinhamento_aprovacao": (0, 1), "similaridade_vocal_minima": (-1, 1)},
        "segmentacao": {"silencio_minimo_ms": (50, 5000, True), "padding_inicio_ms": (0, 1000, True),
                        "padding_fim_ms": (0, 1000, True), "janela_verificacao_ms": (10, 250, True),
                        "rms_maximo_dbfs": (-90, -10), "duracao_minima_segundos": (0.25, 60),
                        "duracao_ideal_segundos": (0.25, 60), "duracao_maxima_preferencial_segundos": (0.25, 60)},
        "inspecao": {"janela_ms": (5, 100, True), "silencio_dbfs": (-90, -10),
                     "silencio_proporcao_alerta": (0.01, 1), "pico_amostra_alerta_dbfs": (-20, 0),
                     "true_peak_alerta_dbtp": (-20, 1), "clipping_limiar_fs": (0.95, 1),
                     "dc_alerta_fs": (0.0001, 0.1), "snr_alerta_db": (0, 80),
                     "dropout_limiar_dbfs": (-120, -30), "dropout_minimo_ms": (10, 1000, True),
                     "dropout_maximo_ms": (10, 1000, True), "tolerancia_duracao_ms": (1, 2000, True),
                     "duracao_maxima_segundos": (1, 600, True), "timeout_segundos": (1, 600, True)},
    }
    for section, checks in limits.items():
        for key, bounds in checks.items():
            require(numeric(profile[section][key], *bounds), f"{section}.{key}")

    audio, asr, treino = (profile[key] for key in ("audio", "asr", "treino"))
    require(audio["passo_busca_ms"] <= audio["busca_corte_ms"], "audio.passo_busca_ms")
    require(audio["fade_ms"] <= 500 * audio["duracao_minima_segundos"], "audio.fade_ms")
    require(asr["motor"] == "faster-whisper" and asr["dispositivo"] == "cpu"
            and asr["precisao"] in ("int8", "float32") and asr["idioma"] == "pt"
            and type(asr["condicionar_texto_anterior"]) is bool, "asr")
    require(treino["motor"] == "piper" and treino["espeak"] == "pt-br"
            and isinstance(treino["voz"], str) and re.fullmatch(r"pt_BR-[a-z0-9-]+", treino["voz"]), "treino")
    require(profile["exportacao"]["motor"] == "piper-onnx", "exportacao.motor")
    require(type(profile["transcricao"]["vad_ativado"]) is bool, "transcricao.vad_ativado")
    alignment = profile["alinhamento"]
    require(alignment["motor"] == "wav2vec2-ctc"
            and alignment["confianca_minima"] <= alignment["confianca_sem_apoio_ctc"], "alinhamento")
    prosody = profile["prosodia"]
    references = prosody["origens_referencia"]
    require(prosody["motor_f0"] == "swiftf0" and prosody["motor_identidade"] == "wespeaker-resnet34"
            and prosody["janela_ms"] <= prosody["pausa_minima_ms"] and prosody["f0_min_hz"] < prosody["f0_max_hz"]
            and isinstance(references, list) and len(references) >= 3
            and all(type(n) is int and n > 0 for n in references)
            and len(references) == len(set(references)), "prosodia")
    emotion = profile["emocao"]
    require(emotion["motor"] == "wav2vec2-emotion"
            and 2 * emotion["duracao_minima_segundos"] <= emotion["janela_maxima_segundos"], "emocao")
    require(profile["fonetica"]["motor"] == "espeak" and profile["fonetica"]["voz"] == "pt-br", "fonetica")
    gate = profile["quality_gate"]
    require(gate["duracao_minima_revisao_segundos"] <= gate["duracao_maxima_revisao_segundos"]
            and gate["cobertura_alinhamento_rejeicao"] <= gate["cobertura_alinhamento_aprovacao"]
            and all(type(value) is bool for key, value in gate.items() if key.startswith("revisar_")), "quality_gate")
    dataset = profile["dataset"]
    proportions = dataset["proporcoes"]
    fields(proportions, defaults["dataset"]["proporcoes"], "dataset.proporcoes")
    require(numeric(dataset["seed"], 0, 2**32 - 1, True)
            and all(numeric(value, 1, 98, True) for value in proportions.values())
            and sum(proportions.values()) == 100, "dataset: seed e proporções")
    inspection = profile["inspecao"]
    require(inspection["janela_ms"] <= inspection["dropout_minimo_ms"] <= inspection["dropout_maximo_ms"]
            and inspection["dropout_limiar_dbfs"] < inspection["silencio_dbfs"], "inspecao.dropout")
    segmentation = profile["segmentacao"]
    require(segmentation["duracao_minima_segundos"] <= segmentation["duracao_ideal_segundos"]
            <= segmentation["duracao_maxima_preferencial_segundos"]
            and segmentation["janela_verificacao_ms"] <= segmentation["silencio_minimo_ms"], "segmentacao")
    validate_selection(profile["curadoria"])
    return profile


def validate_selection(selection):
    for key in ("origens", "origens_validacao"):
        numbers = selection[key]
        require(isinstance(numbers, list) and numbers and all(type(n) is int and n > 0 for n in numbers)
                and len(set(numbers)) == len(numbers), f"curadoria.{key}")
    require(set(selection["origens_validacao"]) < set(selection["origens"]), "curadoria.origens_validacao")
    require(numeric(selection["concordancia_minima"], 0, 1), "curadoria.concordancia_minima")
    overrides = selection["concordancia_por_origem"]
    require(isinstance(overrides, dict) and overrides.keys() <= {str(n) for n in selection["origens"]}
            and all(numeric(value, 0, 1) for value in overrides.values()), "curadoria.concordancia_por_origem")
    reviews = selection["revisoes"]
    require(isinstance(reviews, dict), "curadoria.revisoes")
    for name, review in reviews.items():
        require(CLIP.fullmatch(name) and isinstance(review, dict)
                and review.keys() in ({"texto", "motivo"}, {"destino", "motivo"})
                and all(isinstance(value, str) and value.strip() and not any(c in value for c in "|\n\r")
                        for value in review.values())
                and review.get("destino", "review") == "review", f"curadoria.revisoes.{name}")


def read_dataset(directory):
    path = directory / "manifest.json"
    manifest = read_json(path)
    if manifest.get("tipo") == "dataset-voz" and manifest.get("versao_contrato") == 2:
        from dataset_builder import validate_dataset
        return validate_dataset(directory, manifest)
    require(type(manifest.get("versao_contrato")) is int and manifest["versao_contrato"] == VERSION
            and manifest.get("tipo") == "dataset-voz", str(path))
    require(isinstance(manifest.get("records"), list) and manifest["records"], "records")
    files, groups = set(), {"train": set(), "validation": set(), "review": set()}
    for row in manifest["records"]:
        require(isinstance(row, dict), "records[]")
        name, split, source = (row.get(key) for key in ("file", "split", "source"))
        require(isinstance(name, str) and CLIP.fullmatch(name) and name not in files
                and isinstance(split, str) and split in groups and type(source) is int and source > 0
                and isinstance(row.get("text"), str) and row["text"].strip()
                and not any(c in row["text"] for c in "|\r\n"), "records[]")
        require(sha256(directory / "wavs" / name) == row.get("sha256"), name)
        files.add(name)
        groups[split].add(source)
    require(groups["train"] and groups["validation"] and groups["train"].isdisjoint(groups["validation"]),
            "separação por gravação")
    return manifest
