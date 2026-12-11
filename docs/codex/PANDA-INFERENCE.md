# Catálogo de modelos e adaptadores de inferência

O [catálogo ASR](../../Tools/Asr/model-catalog.json) separa o modelo do [perfil de inferência](PANDA-ASR-PROFILE.md). O par `runtime` e `id` é único. O aplicativo oferece as entradas de `faster-whisper` no seletor WSL e obtém as opções nativas a partir das entradas `whisper.net`. O seletor de arquivos GGML locais continua disponível.

Para cadastrar um modelo faster-whisper, copie o catálogo, adicione uma entrada com `id`, `displayName`, `runtime` e `repository` e confirme que os pesos e o tokenizer já estão no cache local. Selecione a cópia pelo caminho absoluto em `MAESTRINI_ASR_CATALOG` no aplicativo e por `--catalog` no benchmark. Os perfis continuam independentes do cadastro. A execução registra o repositório, a revisão quando disponível e o SHA-256 dos pesos.

| Integração | Validação antes da inferência |
| --- | --- |
| faster-whisper | Compatibilidade do runtime no catálogo, pesos e tokenizer no cache local, idioma compatível com o modelo carregado. |
| Whisper.net | Variante GGML reconhecida e arquivo local disponível. O runtime valida o conteúdo dos pesos ao abrir a fábrica. |
| Piper | Região conhecida e par ONNX/JSON disponível. O worker confirma a presença dos arquivos no WSL antes de carregar a voz. |
| Ollama | A capacidade declarada por `/api/show` distingue chat e embeddings. Quando o runtime não fornece essa informação, o endpoint de inferência decide. As convenções de nome usadas na listagem são somente sugestões de apresentação. |

## Protocolo dos adaptadores

Os registros e as políticas de concorrência estão documentados em [Métricas e recursos de inferência](PANDA-INFERENCE-OBSERVABILITY.md).

O faster-whisper usa o worker versionado `Tools/Asr/asr.py`. O executor recebe o WAV por stdin, o perfil e o modelo por argumentos separados, retorna JSON em stdout e envia diagnósticos a stderr. O benchmark usa o mesmo worker e resolução de catálogo. ASR, Piper e workers musicais WSL compartilham a montagem de argumentos e a execução limitada de processos. Os argumentos de cada worker continuam definidos no próprio adaptador.

O cliente Ollama compartilha o transporte local, os limites de resposta e a validação dos envelopes. Os serviços especializados mantêm os seus prompts e as suas regras de interpretação. Um payload incompleto ou com chamadas a ferramentas é rejeitado antes de chegar a essas regras.

## Regressão

```powershell
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -c Release
dotnet run --project Tests/MusicTutor.Core/MusicTutor.Core.Tests.csproj -c Release
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -c Release -- --wsl-inference-checks
python -B Tests/PandaAi.Core/test_asr.py
```

O último teste .NET exige WSL Ubuntu e verifica se o PID Linux do worker desaparece após cancelar a operação no Windows.

Na validação, um alias cadastrado para os pesos `small` produziu a mesma transcrição e os mesmos metadados no aplicativo e no benchmark. O PID Linux desapareceu após o cancelamento, e o Piper local produziu um WAV válido. A publicação limpa Windows x64 confirmou a presença do catálogo e do worker.
