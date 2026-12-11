# Perfil compartilhado de ASR

O arquivo [default-profile.json](../../Tools/Asr/default-profile.json) é a fonte do perfil distribuído. O aplicativo executa a mesma implementação Python que o benchmark usa no WSL. A seleção do modelo continua na janela de voz e corresponde a `--model` no benchmark. O motor Whisper.net continua disponível no Windows e usa o idioma comum e sua seção `whisperNet`. A origem e a compatibilidade de cada modelo ASR ficam no [catálogo de inferência](PANDA-INFERENCE.md).

## Seleção de perfil

| Onde | Precedência |
| --- | --- |
| Aplicativo | Caminho absoluto em `MAESTRINI_ASR_PROFILE`, depois `%LOCALAPPDATA%/MaestriniDev/PetAi/asr-profile.json`, depois o perfil distribuído. |
| Benchmark | Arquivo passado por `--profile`, depois o arquivo distribuído ao lado de `asr.py`. |

Para ajustar parâmetros, copie o JSON inteiro, edite o arquivo e selecione a mesma cópia nos dois pontos de entrada. Perfis selecionados inválidos geram erro. `whisperNet.cpuThreads` com valor `null` usa metade dos processadores lógicos disponíveis. Em `fasterWhisper`, os campos de VAD com valor `null` usam os padrões do runtime.

O modelo e o cache ficam separados dos parâmetros de inferência. Use o mesmo modelo e, quando o aplicativo usa `MAESTRINI_WHISPER_CACHE`, informe o cache correspondente no benchmark com `--cache-dir`. A resolução de pesos usa arquivos locais e modo offline.

## Rodar o benchmark

No WSL, com o ambiente Python do faster-whisper ativo, execute da raiz do repositório.

```bash
python -B Tools/Asr/asr.py --model small --wav /caminho/audio.wav \
  --profile /caminho/asr-profile.json --reference /caminho/referencia.txt
```

`--reference` é opcional. Quando informada, o script calcula WER por distância de edição, com palavras extraídas por `\w+` e comparação sem distinção de maiúsculas e minúsculas. A transcrição fica na saída padrão da CLI. `--runs-dir` permite escolher o diretório dos registros.

## Histórico por execução

O aplicativo grava em `%LOCALAPPDATA%/MaestriniDev/PetAi/AsrRuns`. O benchmark grava em `~/.local/state/maestrini/asr-runs` por padrão. Cada arquivo JSON registra um snapshot do perfil solicitado, origem, motor, modelo, identidade do áudio e dos pesos quando disponível, versões conhecidas, estado e tempo decorrido. No faster-whisper, o histórico também identifica o worker por SHA-256. A duração registrada inclui a preparação e a carga do modelo. O WAV e o texto reconhecido ficam fora do histórico.

`effectiveConfiguration` contém os valores que o motor reportou ou que foram aplicados de forma explícita. Propriedades sem observação ficam em `null`, inclusive metadados de execuções interrompidas antes do retorno do worker. Assim, `int8` no perfil pode aparecer como `int8_float32` na execução. O campo `requestedConfiguration` pode ser salvo como perfil para repetir os parâmetros em uma execução futura. Compare também as identidades do áudio, do modelo e do runtime ao interpretar os resultados.

## Validação

```powershell
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -c Release
dotnet run --project Tests/TaskNotes/TaskNotes.Tests.csproj -c Release -- --pet-voice-checks
python -B Tests/PandaAi.Core/test_asr.py
```

A comparação no WSL usou o mesmo WAV falado em português, sintetizado localmente, o perfil com beam 1 e seed 42, e os pesos `small` do cache instalado. Aplicativo e benchmark devolveram a mesma transcrição e coincidiram nos hashes do áudio, do modelo e do worker, nas versões do runtime e nas configurações solicitada e efetiva. O runtime reportou `int8_float32` para o valor `int8` solicitado. O WER dessa entrada sintética caracteriza somente a amostra usada.
