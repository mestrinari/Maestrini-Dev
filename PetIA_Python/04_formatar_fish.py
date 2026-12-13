"""Exemplo isolado de formatação de texto para o Fish."""

import json


def formatar_fish(texto: str, emocao: str) -> dict:
    return {
        "texto": f"[{emocao}] {texto}",
        "simulado": True,
    }


if __name__ == "__main__":
    resposta = "Claro! Vamos fazer um teste curto com a voz do Panda."
    print(json.dumps(formatar_fish(resposta, "happy"), ensure_ascii=False, indent=2))
