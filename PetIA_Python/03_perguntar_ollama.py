"""Envia uma pergunta de exemplo ao Qwen pelo Ollama local."""

import json
import sys
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


MODELO = "qwen3:4b"
ENDERECO = "http://127.0.0.1:11434/api/chat"


def perguntar_ollama(pergunta: str) -> dict:
    dados = {
        "model": MODELO,
        "messages": [
            {"role": "system", "content": "Responda em português brasileiro em uma frase curta."},
            {"role": "user", "content": pergunta},
        ],
        "stream": False,
        "think": False,
    }
    requisicao = Request(
        ENDERECO,
        data=json.dumps(dados).encode("utf-8"),
        headers={"Content-Type": "application/json"},
    )
    with urlopen(requisicao, timeout=300) as resposta:
        resultado = json.load(resposta)

    conteudo = resultado.get("message", {}).get("content", "")
    texto = conteudo.rpartition("</think>")[2].strip()
    if not resultado.get("done") or not texto:
        raise ValueError("O Ollama não retornou uma resposta completa.")

    return {
        "modelo": resultado["model"],
        "pergunta": pergunta,
        "texto": texto,
    }


if __name__ == "__main__":
    pergunta = "Escreva uma frase de boas-vindas ao projeto Pet IA."
    print(f"Enviando ao {MODELO} e aguardando a resposta...", file=sys.stderr)
    try:
        resultado = perguntar_ollama(pergunta)
    except HTTPError as erro:
        detalhe = erro.read().decode("utf-8", errors="replace")
        sys.exit(f"O Ollama retornou HTTP {erro.code}. {detalhe}")
    except (URLError, TimeoutError, ValueError) as erro:
        sys.exit(f"Falha na execução do Ollama local. {erro}")
    print(json.dumps(resultado, ensure_ascii=False, indent=2))
