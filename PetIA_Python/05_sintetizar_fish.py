"""Exemplo isolado de uma resposta simulada da síntese Fish."""

import json


def sintetizar_fish(texto: str, voz: str) -> dict:
    return {
        "voz": voz,
        "texto": texto,
        "status": "síntese simulada",
        "simulado": True,
    }


if __name__ == "__main__":
    fala = "[happy] Olá, aqui é o Panda."
    print(json.dumps(sintetizar_fish(fala, "Panda"), ensure_ascii=False, indent=2))
