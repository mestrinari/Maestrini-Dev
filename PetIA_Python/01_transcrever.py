"""Exemplo isolado de transcrição simulada."""

import json


def transcrever(caminho_audio: str) -> dict:
    return {
        "audio": caminho_audio,
        "texto": "A gente vamos testar a voz do Panda.",
        "simulado": True,
    }


if __name__ == "__main__":
    audio = "gravacao_exemplo.wav"
    print(json.dumps(transcrever(audio), ensure_ascii=False, indent=2))
