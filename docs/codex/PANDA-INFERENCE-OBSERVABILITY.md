# Métricas e recursos de inferência

Cada execução observada produz um JSON com ID, estado final, estágio, motor, operação e métricas em milissegundos, bytes ou contagens. O histórico ASR permanece em `%LOCALAPPDATA%/MaestriniDev/PetAi/AsrRuns`. As outras execuções usam `%LOCALAPPDATA%/MaestriniDev/PetAi/InferenceRuns`, com destino alternativo em `MAESTRINI_INFERENCE_LOG_DIR`. O benchmark preserva seu diretório e adota os mesmos nomes de métricas. Operações de transcrição e revisão na mesma ação da janela de voz compartilham `pipelineId`. As etapas observadas de uma análise musical ou de um lote de embeddings também podem ser agrupadas pelo ID do fluxo.

Os arquivos são publicados por renomeação após a serialização. O histórico inclui códigos HTTP ou de saída quando conhecidos e o tipo/código da falha. Prompts de conversa, transcrições, tokens de autenticação, stdout e stderr ficam fora do registro. O snapshot ASR continua incluindo o prompt inicial que faz parte do perfil. `null` representa ausência de medição. Zero representa uma medição disponível.

| Métrica | Interpretação |
| --- | --- |
| `elapsedMs`, `queueMs` | Tempo total antes da gravação do registro e tempo de admissão local. O timeout do adaptador começa após a admissão, e o cancelamento vale também na fila. |
| `runtimeStartupMs`, `modelLoadMs`, `inferenceMs`, `validationMs` | Fases observadas pelo adaptador. O launcher mede o tempo de iniciar o processo, e o faster-whisper informa separadamente a inicialização dentro do worker. No Whisper.net, a reutilização da fábrica deixa a métrica de carga ausente. |
| `providerTotalMs` | Tempo total do processo externo ou duração total informada pelo Ollama. |
| `inputTokens`, `outputTokens`, `outputTokensPerSecond` | Contagens e taxa baseadas nos campos informados pelo Ollama. A taxa usa o tempo de geração. |
| `audioSeconds`, `segments`, `realTimeFactor` | Duração, segmentos observados e razão entre tempo de inferência e duração do áudio, quando ambos existem. |
| `hostAvailableBeforeBytes`, `hostAvailableAfterBytes`, `appWorkingSetBytes` | Amostras da memória física disponível no Windows e do working set do processo Panda. |
| `workerCpuMs`, `workerPeakRssBytes`, `workerAvailableMemoryBytes` | CPU, pico de RSS do processo faster-whisper e amostra de memória disponível no hospedeiro Linux que executa o worker. |

## Admissão de recursos

O Panda controla conjuntamente as inferências locais que inicia em Whisper.net, faster-whisper, Ollama, Piper e nos workers de análise musical. As vagas permanecem ocupadas até o fim da operação observada ou da limpeza do processo. O controle mantém as políticas de residência já existentes do Whisper.net e do Ollama. Fish Audio mantém registro de execução e usa o serviço remoto sem ocupar uma vaga local.

| Variável | Padrão | Efeito |
| --- | --- | --- |
| `MAESTRINI_INFERENCE_MAX_PARALLEL` | `2` | Limite simultâneo de 1 a 16. Use 1 para exclusividade dentro do processo Panda. |
| `MAESTRINI_INFERENCE_MAX_QUEUED` | `16` | Limite de espera de 0 a 128. Ao atingir o limite, novas operações recebem diagnóstico imediato. |
| `MAESTRINI_INFERENCE_QUEUE_POLICY` | `wait` | `wait` permite esperar com cancelamento. `reject` recusa imediatamente se as vagas estiverem ocupadas. |
| `MAESTRINI_INFERENCE_MIN_FREE_MIB` | `0` | Reserva opcional de memória física no Windows. Uma medida abaixo da reserva rejeita a admissão. |

As alterações de configuração entram em vigor ao reiniciar o Panda. A reserva é verificada no início de cada operação e depende de uma medida disponível. O limite coordena um processo Panda. Benchmarks iniciados pelo terminal e clientes externos do Ollama mantêm seu próprio processo e sua própria concorrência.

Os testes de regressão podem ser executados com `dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -c Release` e `python -B Tests/PandaAi.Core/test_asr.py`.

## Consultar o histórico

No PowerShell, este exemplo agrupa as execuções por motor e estado e calcula a média das durações efetivamente medidas.

```powershell
$root = Join-Path $env:LOCALAPPDATA 'MaestriniDev/PetAi'
Get-ChildItem (Join-Path $root 'AsrRuns'), (Join-Path $root 'InferenceRuns') -Filter '*.json' -ErrorAction SilentlyContinue |
    ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json } |
    Group-Object engine, status |
    ForEach-Object {
        $times = $_.Group | ForEach-Object { $_.metrics.inferenceMs } | Where-Object { $null -ne $_ }
        [pscustomobject]@{
            MotorEstado = $_.Name
            Execucoes = $_.Count
            InferenciasMedidas = @($times).Count
            InferenciaMediaMs = ($times | Measure-Object -Average).Average
        }
    }
```
