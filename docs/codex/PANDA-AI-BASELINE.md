# Baseline das etapas 01 a 03 do Panda AI

Referência versionada em 11/12/2026: `9d8dab1eb8759b1f1bfd512226318ddfe5d31212` (595 arquivos rastreados). O checkout também continha `docs/api.md` fora do Git. A análise do laboratório foi fornecida em texto. As medições e os snapshots históricos permanecem nas suas fontes.

## Fluxos na referência

| Fluxo | Entrada, execução e saída |
| --- | --- |
| Voz no Windows | `PetVoiceWindow` valida e, se necessário, normaliza WAV para PCM mono a 16 kHz em `PreparedWaveInput`. `WhisperTranscriptionService` usa Whisper.net 1.9.1, GGML local escolhido na janela (padrão `ggml-base.bin`), português, metade dos processadores lógicos e prompt técnico. A fábrica fica em memória enquanto o serviço da janela estiver ativo. |
| Voz no WSL | `WslWhisperService` usa `PetWslConfiguration` e `PetProcessRunner`. O worker faster-whisper aceita small e medium, usa CPU, INT8, oito threads, beam 5, VAD ativo, idioma pt e cache exclusivamente local. O resultado operacional é texto. |
| Revisão e chat | `TranscriptProofreaderService`, `LiveDraftAgentService` e `PetChatService` usam Ollama em loopback. O padrão de chat é `qwen3:4b` na porta 11434. Revisão e rascunho resolvem modelos a partir do perfil e do ambiente. O resultado fica na janela, no rascunho em memória ou em arquivo `.manote` após confirmação. |
| Síntese | Piper usa arquivos ONNX locais com execução WSL. Fish Audio usa o serviço HTTP externo quando selecionado e grava os áudios no diretório configurado. |
| Música | `GuitarTutorWindow` chama `WslMusicAnalysisService` com WAV, modo e opções. `analyze_music.py` executa SwiftF0, PESTO, Chordino, BTC ou Basic Pitch. `analyze_piano.py` executa a transcrição de piano. Demucs, BANQUET e Beat This têm workers próprios. |

A configuração de IA está em `%LOCALAPPDATA%/MaestriniDev/PetAi/pipeline-config.json`. A base de contexto do Pet usa `PetAi/Knowledge/knowledge-index.json`. A base musical usa `MusicTutor/KnowledgeBase/catalog.json` e JSON por música em `songs/<id>/runs`. O laboratório musical reabre e combina resultados salvos. A versão de referência não registra, por operação ASR, os hashes do áudio e dos pesos nem os parâmetros resolvidos completos para replay.

`PetWslConfiguration`, `MusicWslConfiguration` e `PetChatConfiguration` são as fontes dos nomes das variáveis `MAESTRINI_*` e de seus padrões. Elas resolvem distribuição, usuário, executáveis, caches, checkpoints, modelo, porta e prazo conforme a integração. `requirements-asr.txt` estava vazio. O código da aplicação tem alvo .NET 10 e a validação local usou SDK 11.0.100, runtime Windows Desktop 10.0.15, Node 26.13.1 e Python 3.15.2 em `.venv`.

## Artefatos locais verificados

Checkpoints BTC em `D:/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/BTC`, identificados pela leitura dos bytes. A inspeção dos metadados do pickle foi estática. Ambos trazem `std` como escalar NumPy de 64 bits.

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `btc_model.pt` | 12154754 | `71c2c5db17e8c43b8a9a9da5db36ef2d667158c07a214eba16344c154c00bf54` |
| `btc_model_large_voca.pt` | 12229576 | `1673d23f8f9a55ae7f9e8b80a51da616debb22675b8d8b67ea6ce0ef37b0ab51` |

O cache de manifestos do Ollama apresentava `bge-m3:latest`, `gemma4:12b`, `gemma4:e2b`, `nomic-embed-text:latest`, `qwen2.5:3b`, `qwen2.5:7b`, `qwen3:4b`, `qwen3-embedding:0.6b` e `qwen3.5:{2b,4b,9b}`. A disponibilidade para inferência e as versões dos runtimes WSL ficam pendentes de verificação no ambiente com acesso à distribuição.

## Caracterização anterior às correções

| Verificação | Resultado da referência |
| --- | --- |
| Release Windows x64 | Publicação limpa e verificação de layout aprovadas com caminho temporário curto. |
| Suítes .NET | 945 verificações em oito suítes completas. PandaAi.Core 283, MusicTutor.Core 231, MusicRhythm.Core 202. Editor WPF 114 verificações em execução separada e suíte do instalador aprovada. |
| Python | Sete verificações de Beat This e Demucs aprovadas. Duas suítes de guitarra bloqueadas pela falta de NumPy na venv local. |
| Restrições ambientais | IPC do Windows e tabelas nativas de rede retornaram acesso negado. O WSL retornou `E_ACCESSDENIED`. O feed de vulnerabilidades NuGet estava inacessível. |
| Configuração do Pet | JSON corrompido devolvia padrões. Listas vazias voltavam com regras padrão. Uma credencial sintética foi localizada em texto simples no arquivo novo. |
| Worker musical | Sucesso, falha parcial e falha total retornavam código 0. A falha total devolvia avisos, nenhum resultado e podia ser publicada no cache. |
| Laboratório histórico | A referência registra 86 de 105 inferências VAD do corpus Fish. Os resultados do conjunto e da amostra A01 têm caráter histórico. |

Para reexecutar os testes Core em Release, use `dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -c Release` e `dotnet run --project Tests/MusicTutor.Core/MusicTutor.Core.Tests.csproj -c Release`. A validação integrada está em `Tests/Run-Validation.ps1`.

## Verificações após as correções

- A validação direta no WSL alcançou Python 3.14.4, PyTorch 2.15.0+cpu e NumPy 1.26.4. Os dois checkpoints BTC carregaram em modo restrito, cada um com 221 tensores e estatísticas de normalização válidas. O worker BTC processou um WAV sintético e retornou `Completed`.
- O worker de piano identificou o script e o checkpoint padrão por SHA-256 no WSL. A inspeção do ASR encontrou faster-whisper 1.2.1 e CTranslate2 4.9.1. O cache padrão pesquisado estava sem os modelos small e medium, portanto o teste de inferência ASR ficou pendente.
- Os testes focados do worker ficam em `Tests/MusicTutor.Core/test_analyze_music.py`. Os testes dos fluxos de voz WPF podem ser executados com `dotnet run --project Tests/TaskNotes/TaskNotes.Tests.csproj -c Release -- --pet-voice-checks`.
- As duas verificações do BANQUET passaram no WSL após corrigir o nome chamado para ler os quadros de áudio. As duas verificações do algoritmo de timbres falharam no mesmo ambiente: erro fora da tolerância na segunda fonte e ausência de sugestões de referência. A implementação de timbres e sua suíte coincidem com os arquivos do commit de referência.
- A validação Release completou as oito suítes Core e Tipografia, com 962 verificações aprovadas. TaskNotes WPF parou após 141 verificações na colagem HTML em TXT. A mesma asserção falhou numa cópia limpa de `9d8dab1`. Em execuções separadas, passaram os 26 testes de voz WPF, 14 de encerramento por IPC, 114 do editor de imagem, a validação de rede local e a publicação limpa para Windows x64.

A configuração legada passa ao esquema versionado na próxima gravação bem-sucedida. A credencial Fish Audio passa a usar DPAPI da conta atual do Windows. Em caso de configuração corrompida ou incompatível, restaure uma cópia válida ou guarde o arquivo antigo fora do caminho ativo antes de criar outra configuração. O campo `AllowKnowledgeFallback` controla se revisão e rascunho prosseguem quando a base de conhecimento falha.

O worker musical informa `status` e `engine_status`. A aplicação exibe resultados parciais e permite nova tentativa, rejeita falhas totais antes de armazenar o resultado e verifica a identidade dos arquivos relevantes do worker. Quando a identidade não pode ser verificada, a análise segue com uma execução nova.
