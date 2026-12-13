"""Exemplo isolado de revisão de português simulada."""

import json


def revisar_ptbr(texto: str) -> dict:
    return {
        "original": texto,
        "texto": texto.replace("A gente vamos", "A gente vai"),
        "simulado": True,
    }


if __name__ == "__main__":
    transcricao = "A gente vamos testar a voz do Panda."
    print(json.dumps(revisar_ptbr(transcricao), ensure_ascii=False, indent=2))
