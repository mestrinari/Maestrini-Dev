# api.md — Plano de melhoria do HTTP, montagem de chamadas, downloads e observabilidade de IA

> Status: **planejamento** (nenhum código alterado). Base: leitura estática do repositório em 2026-12-11. Estimativas em dias são aproximadas (1 dev, sem imprevistos).
> Complementa a auditoria `auditoria_http_workflows.md` (achados S1–S7 e R1–R7 citados abaixo).

## Sumário

1. [Objetivos e escopo](#1-objetivos-e-escopo)
2. [Diagnóstico: por que montar um cURL dá erro](#2-diagnóstico-por-que-montar-um-curl-dá-erro)
3. [Arquitetura-alvo](#3-arquitetura-alvo)
4. [Observabilidade de todas as chamadas de IA](#4-observabilidade-de-todas-as-chamadas-de-ia)
5. [Montagem de chamadas (cURL, builder, variáveis)](#5-montagem-de-chamadas)
6. [Download e saída de respostas](#6-download-e-saída-de-respostas)
7. [Reativação da pilha React/WebView2](#7-reativação-da-pilha-reactwebview2)
8. [Fases, tarefas e critérios de aceite](#8-fases-tarefas-e-critérios-de-aceite)
9. [Testes](#9-testes)
10. [Riscos e decisões em aberto](#10-riscos-e-decisões-em-aberto)
11. [Apêndices](#11-apêndices)

---

## 1. Objetivos e escopo

| # | Objetivo | Resultado mensurável |
|---|---|---|
| O1 | **Montar cURL sem erro** | ≥ 95% de um corpus de 60 comandos reais (Chrome bash/cmd, Postman, docs de API, Fish, Ollama) importa sem exceção; o restante gera aviso apontando o trecho, nunca um erro genérico |
| O2 | **Montar chamadas sem decorar sintaxe** | Params, headers e forms em tabela; codificação automática; "requisição final" visível antes de enviar; variáveis `{{x}}` |
| O3 | **Baixar o que a chamada devolve** | Salvar *depois* de ver a resposta; nome inferido; progresso; cancelar; pré-visualizar imagem, áudio, PDF, JSON |
| O4 | **Observar 100% das chamadas de IA** | Toda chamada HTTP (Ollama, Fish) e todo processo de IA (Whisper/Piper/WSL) gera um registro com duração, estado, modelo e tokens, correlacionado ao fluxo do Pet |
| O5 | **Reativar a pilha React/bridge** | `ReactWindow`, `NativeHttpBridge` e contratos voltam a compilar, atrás de *feature flag*, usando o mesmo gateway e o mesmo monitor |

**Interpretação de "reativar tudo":** a pilha desativada em [Maestrini Dev.csproj L17](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Maestrini%20Dev.csproj#L17) (`ReactWindow.cs`, `NativeHttpBridge.cs`, `Contracts\DesktopContracts.cs`). O protótipo `Cubo3D` (também fora do build) **não** tem relação com HTTP e fica fora do escopo. Confirme em [D1](#10-riscos-e-decisões-em-aberto).

**Fora de escopo:** captura de pacotes (Pktmon), proxy MITM (já funcionam; só ganham deduplicação), geração de código de cliente em outras linguagens (fase de extras).

---

## 2. Diagnóstico: por que montar um cURL dá erro

Tudo abaixo vem da leitura de [CurlImporter.cs](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs), [QueryParameterEditor.cs](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/QueryParameterEditor.cs) e [ApiWindow.xaml.cs](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ApiWindow.xaml.cs). Os comportamentos foram deduzidos do código, **não** executados. A Fase 0 os confirma com testes.

### 2.1 Causas raiz (por impacto)

| # | Causa | Evidência | Exemplo que falha hoje |
|---|---|---|---|
| C1 | **Só aceita Bash puro.** Qualquer `$` fora de aspas simples é rejeitado | [L144](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L144), [L162](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L162) | "Copy as cURL (bash)" do Chrome usa `$'...'` quando o corpo tem `\n`, aspas ou Unicode |
| C2 | **CMD e PowerShell não são entendidos.** `^` vira caractere literal; crase (`` ` ``) é rejeitada | L123-L162 | "Copy as cURL (cmd)": `curl "https://x" ^` ⏎ `-H "a: b" ^` |
| C3 | **Qualquer opção fora de uma lista de 12 explode** com "Opção cURL não suportada" (sem dizer qual) | [L91](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L91) | `-k`, `-i`, `-v`, `-o`, `-O`, `-I`, `-F`, `-b`, `-A`, `-e`, `-m`, `-G`, `--data-urlencode`, `--connect-timeout`, `--http1.1`, `--json`, `--retry` |
| C4 | **Flags curtas combinadas não existem** | switch compara o token inteiro | `-sSL`, `-fsSL`, `-sS`, `-kL` (o padrão do *quick start* de qualquer doc) |
| C5 | **Não importa multipart (`-F`)** | sem case | `curl -F "file=@a.mp3" -F "model=x" …` |
| C6 | **Rejeita `@arquivo`** | [L71](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L71) | `--data-binary @body.json` |
| C7 | **Rejeita corpo em GET/HEAD**, mesmo com `-X GET` explícito, e não entende `-G` | [L103](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L103) | `curl -G -d "q=a" url` |
| C8 | **Exige URL com esquema** e o prefixo `curl` na primeira palavra | [L12](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L12), [L98](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/CurlImporter.cs#L98) | `$ curl localhost:11434/api/tags`, texto copiado com `PS C:\>`, comentários `#` |
| C9 | **`-u usuario` sem senha e `-H 'X:'` são erros** | L77, L65 | Comandos de doc com senha omitida |
| C10 | **Erros genéricos e fora do contexto.** Uma linha em `StatusText`, sem posição, sem destaque no texto colado | [ApiWindow L144-L145](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ApiWindow.xaml.cs#L142-L146) | Todos os acima |
| C11 | **`-d` com JSON vira "Texto"**, sem validação nem formatação JSON | L106-L108 | `-H 'Content-Type: application/json' -d '{...}'` |
| C12 | **O editor de parâmetros exige URL-encoding manual** e rejeita espaço, `&` e `#` | [QueryParameterEditor L18-L19](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/QueryParameterEditor.cs#L18-L19) | Digitar `q=olá mundo` dá erro |
| C13 | **Não há "requisição final"**: o usuário não vê o que será enviado | — | Erros só aparecem depois do envio |
| C14 | **Não há exportar para cURL** (não dá para validar o ida-e-volta nem compartilhar) | — | — |

> [!NOTE]
> A rejeição de `$`, `` ` `` e operadores (`| & ; < >`) é **correta como segurança** (impede executar ou expandir shell). O problema é rejeitar *tudo* em vez de interpretar a sintaxe literal segura (`$'…'`) e de avisar de forma precisa. O novo parser continua sem avaliar nada: só *lê*.

### 2.2 Outros problemas de montagem na UI

- Headers em caixa de texto livre: erro "linha N" sem destaque.
- Form/multipart usam `nome=valor` por linha, sem tabela.
- Salvar resposta exige **decidir antes de enviar** ([L70-L75](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ApiWindow.xaml.cs#L70-L75): `SaveFileDialog` com nome fixo `response.bin`).
- Não há variáveis nem ambientes; cada chamada repete `base_url` e token.
- Não há histórico das chamadas enviadas (só o monitor volátil, sem corpo).
- O tile `collections` abre `ConsoleWindow` ([MainWindow.xaml.cs L118](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/MainWindow.xaml.cs#L118)), embora exista `CollectionsWindow`. Verificar se é intencional.

---

## 3. Arquitetura-alvo

### 3.1 Princípios

1. **Uma única porta de saída HTTP** (`HttpGateway`). Nenhum serviço cria `HttpClient` solto.
2. **Observar por construção:** o monitor é um `DelegatingHandler` no pipeline, não código espalhado nos serviços.
3. **Um modelo único** (`HttpCallSpec`) que alimenta UI, cURL (importar/exportar), persistência e ponte React.
4. **Falhar com precisão:** importar com avisos; erro sempre com posição e nome da opção, **nunca com o valor** (valores podem ser segredos).
5. **Privacidade primeiro:** prompts de IA contêm voz transcrita. O padrão é registrar *metadados*, e corpo só sob escolha explícita, só em memória.
6. **Migrar sem quebrar:** manter fachadas (`ApiTrafficMonitor`, `NativeApiService`, assinaturas `internal AskAsync(HttpClient, …)`) até o fim, porque [HttpFlow.Core](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Tests/HttpFlow.Core/HttpFlow.Core.Tests.csproj) compila esses arquivos por *link*.

### 3.2 Visão geral

```mermaid
flowchart TB
  subgraph UI["Entradas"]
    AW[ApiWindow<br/>builder + cURL]
    PV[PetVoiceWindow<br/>fluxo do Pet]
    MT[MusicTutor / RAG]
    RW[ReactWindow<br/>bridge v2]
  end
  AW --> SPEC[HttpCallSpec<br/>modelo único]
  RW --> SPEC
  PV --> AIC[OllamaClient / FishTtsClient]
  MT --> AIC
  SPEC --> GW[HttpGateway]
  AIC --> GW
  GW --> H1[ObservingHandler<br/>Tee + métricas + redação]
  H1 --> H2[ResiliencePolicy<br/>timeout, retry, health]
  H2 --> NET[(Rede / Ollama / Fish)]
  H1 --> LOG[(CallLog<br/>anel em memória)]
  PR[PetProcessRunner<br/>Whisper/Piper/WSL] --> SCOPE[AiOperationScope]
  SCOPE --> LOG
  PXY[Proxy Titanium] --> LOG
  LOG --> MON[WorkflowsWindow<br/>abas HTTP / IA / Conexões]
  GW --> SPOOL[(ResponseSpool<br/>arquivo temporário)]
  SPOOL --> DL[DownloadService + Preview]
```

### 3.3 Estrutura de pastas (nova)

```
Services/Http/
  Model/        HttpCallSpec.cs  CallRecord.cs  CallEnums.cs  RequestVariables.cs
  Curl/         CurlTokenizer.cs  CurlDialect.cs  CurlOptions.cs  CurlParser.cs  CurlExporter.cs  CurlDiagnostics.cs
  Gateway/      HttpGateway.cs  RequestBuilder.cs  ManualRedirect.cs  ResiliencePolicy.cs
  Observe/      ObservingHandler.cs  TeeContent.cs  CallLog.cs  Redactor.cs  SecretRegistry.cs  AiMetricsExtractors.cs  AiOperationScope.cs  WorkflowRun.cs
  Download/     ResponseSpool.cs  DownloadService.cs  FileNameResolver.cs  MediaTypes.cs
  Clients/      OllamaClient.cs  FishTtsClient.cs
Services/ApiTrafficMonitor.cs   (vira fachada sobre CallLog durante a migração)
Services/NativeApiService.cs    (vira fachada sobre HttpGateway)
```

### 3.4 Contratos principais (C#)

```csharp
public enum CallCategory { UserApi, OllamaChat, OllamaEmbed, OllamaAdmin, FishTts, Bridge, ProxyCapture, Process, InProcess }
public enum CallState { Pending, Sending, Receiving, Completed, HttpError, Failed, Timeout, Cancelled, Interrupted }
public enum CaptureLevel { Off, Metadata, Preview, Full }          // padrão: Metadata

public sealed record HttpCallSpec(
    Guid Id, string Name, string Method, string Url,
    IReadOnlyList<KeyValue> Query,       // {Key, Value, Enabled, Secret}
    IReadOnlyList<KeyValue> Headers,
    AuthSpec Auth, BodySpec Body,        // Json | Text | Form | Multipart(parts[]) | Binary(file) | GraphQL(query, variablesJson)
    TransportOptions Options);           // TimeoutMs, ConnectTimeoutMs, FollowRedirects, MaxRedirects, InsecureTls(=false), Http version

public sealed record CallRecord(
    Guid Id, Guid? CorrelationId, string? ParentId,
    CallCategory Category, string Operation,      // "pet.chat", "pet.proofread", "fish.tts", "music.embed"...
    string? Model, string Method, string SafeUrl,
    CallState State, int? Status,
    DateTimeOffset Started, long? TtfbMs, long DurationMs,
    long BytesOut, long BytesIn, int Attempt,
    AiMetrics? Ai,                                 // tokens, load, eval, done_reason
    string? ErrorKind, string? ErrorMessage,       // sem segredos
    CapturedBody? Request, CapturedBody? Response, // nulos em Metadata
    IReadOnlyList<ArtifactRef> Artifacts);         // arquivo de áudio gerado, spool

public sealed record AiMetrics(int? PromptTokens, int? OutputTokens, long? TotalNs, long? LoadNs, long? EvalNs,
                               double? TokensPerSecond, string? DoneReason, int? InputChars, long? OutputBytes);
```

---

## 4. Observabilidade de todas as chamadas de IA

### 4.1 Inventário do que precisa ser observado

| Operação (`Operation`) | Hoje | Local do código | Tipo | Ação |
|---|---|---|---|---|
| `pet.chat` | `HttpClient` estático, `UseProxy=false` | [PetChatService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/PetChatService.cs) | HTTP Ollama | Migrar para `OllamaClient` |
| `pet.proofread` | idem | [TranscriptProofreaderService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/TranscriptProofreaderService.cs) | HTTP Ollama | idem |
| `pet.livedraft` | idem | [LiveDraftAgentService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/LiveDraftAgentService.cs) | HTTP Ollama | idem |
| `fish.direct` | idem | [FishAudioEmotionDirectorService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/FishAudioEmotionDirectorService.cs) | HTTP Ollama | idem |
| `music.tutor` | idem | [MusicTutorChatService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/MusicTutor/MusicTutorChatService.cs) | HTTP Ollama | idem |
| `music.rag` | idem | [MusicRagChatService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/MusicTutor/Knowledge/MusicRagChatService.cs) | HTTP Ollama | idem |
| `music.embed` / `ollama.models` | idem | [MusicEmbeddingClient](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/MusicTutor/Knowledge/MusicEmbeddingClient.cs) | HTTP Ollama | idem |
| `ollama.health` | `ProbeClient` | [OllamaRuntimeService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/OllamaRuntimeService.cs) | HTTP (sonda) | Registrar com categoria `OllamaAdmin`, agrupada e colapsável |
| `fish.tts` | `SharedHttpClient` (proxy do sistema) | [FishAudioTtsService](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/PetAi/FishAudioTtsService.cs) | HTTP nuvem | Migrar para `FishTtsClient`; registrar o arquivo gerado como *artefato* |
| `pet.whisper` | processo WSL / Whisper.net | `WslWhisperService`, `WhisperTranscriptionService` | Processo / in-process | `AiOperationScope` |
| `pet.piper` | processo WSL | `WslPiperVoice`, `PetProcessRunner` | Processo | idem |
| `music.stems`, `music.analysis`, `music.beats` | processos Python/WSL | `WslStemSeparationService`, `WslMusicAnalysisService`, `BeatThisWorker`, `MusicPythonWorker` | Processo | idem (Fase 4b) |
| `user.api` | `NativeApiService` | [ApiWindow](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ApiWindow.xaml.cs) | HTTP usuário | Migrar para o gateway |
| `bridge.http` | `NativeHttpBridge` | [NativeHttpBridge](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/NativeHttpBridge.cs) | HTTP React | Migrar (seção 7) |

### 4.2 Componentes

**`ObservingHandler : DelegatingHandler`** (único ponto de registro HTTP)
- `Begin` ao receber a requisição. Lê metadados de `request.Options` (`Operation`, `Model`, `Category`, `InputChars`), definidos pelo chamador. Assim o handler não precisa conhecer o domínio.
- Usa `HttpCompletionOption.ResponseHeadersRead` e envolve `response.Content` em **`TeeContent`**. Ele conta bytes e guarda um *preview* (até N KiB) **sem alterar o fluxo** (seguro para streaming/NDJSON/SSE). O registro passa a `Receiving` e só vira `Completed` quando o stream termina; se for descartado antes, vira `Interrupted`.
- Mede `TtfbMs` (cabeçalhos recebidos) e `DurationMs` (fim do corpo).
- Classifica falhas em `ErrorKind` (`dns`, `connect_refused`, `tls`, `timeout`, `cancelled`, `reset`, `http_4xx`, `http_5xx`, `invalid_json`), em vez de só o nome da exceção (item R7 da auditoria).
- Em `Preview`/`Full`, passa o texto por `Redactor` antes de gravar.

**`AiMetricsExtractors`** (por categoria, sobre o JSON final, só se couber no preview):
- Ollama `/api/chat` e `/api/embed`: `prompt_eval_count`, `eval_count`, `total_duration`, `load_duration`, `eval_duration`, `done_reason`, quando presentes. Calcula `TokensPerSecond = eval_count / eval_duration`.
- Fish `/v1/tts`: `InputChars` (texto já formatado), `OutputBytes`, `format`, `model`.

**`WorkflowRun` (correlação).** `AsyncLocal<WorkflowRun>` com `WorkflowRun.Begin("pet.voice-turn")`, chamado no início do ciclo de `PetVoiceWindow` (gravar → transcrever → revisar → perguntar → falar). O handler e o `AiOperationScope` leem o contexto e preenchem `CorrelationId`, então o monitor mostra uma **árvore por turno**.

**`AiOperationScope`** (processos e in-process): `using var s = AiOperationScope.Begin("pet.whisper", model: "...")`. Registra duração, código de saída, tamanho de stdout/stderr (nunca o conteúdo). Pontos de instrumentação: `PetProcessRunner.RunAsync`, `WhisperTranscriptionService`, `WslStemSeparationService` e correlatos.

**`CallLog`** (substitui o estado estático):
- Anel de 1.000 registros (hoje 300). Orçamento de memória para corpos de 32 MiB, com despejo LRU dos *corpos* antes dos registros.
- API: `Begin/Update/Complete`, `SnapshotSince(revision)`, eventos de mudança (para evitar *polling* de 350 ms).
- `ApiTrafficMonitor` continua existindo como fachada (mesmos métodos estáticos), delegando ao `CallLog`.

**`Redactor` + `SecretRegistry`** (corrige S2):
- Headers: lista atual + `proxy-authorization`, `x-api-key`, `x-auth-token`, `x-amz-security-token`, `set-cookie`.
- Query: atual + `key`, `sig`, `signature`, `x-amz-*`, `jwt`, `auth`, `code`, `client_secret`, `access_key`.
- **Path:** padrões `bot\d+:[\w-]{20,}`, webhooks do Slack, segmentos com ≥ 32 caracteres hexadecimais/base64.
- **Corpo (Preview/Full):** chaves JSON `api_key|password|secret|token|authorization…`; valores que casam `eyJ…` (JWT), `sk-…`, `AKIA…`, `Bearer …`.
- **`SecretRegistry`:** a ApiKey do Fish, o `_sessionAuth` e as variáveis marcadas como `Secret` se registram na carga. Qualquer texto capturado é varrido por **igualdade exata** com esses valores, o que cobre o que nenhuma regex prevê.

### 4.3 Níveis de captura e privacidade

| Nível | O que guarda | Onde | Padrão |
|---|---|---|---|
| `Off` | nada | — | — |
| `Metadata` | tudo da tabela `CallRecord`, sem corpos | memória | **Sim** (todas as categorias) |
| `Preview` | corpo redigido, até 32 KiB, expira em 30 min | só memória | opt-in por categoria |
| `Full` | corpo redigido, até 1 MiB, até o fim da sessão | só memória | opt-in, com faixa vermelha "Captura completa ativa" na janela |

- **Nada de corpo vai a disco** por padrão. Exportar JSON exclui corpos, a menos que o usuário marque "incluir corpos" e confirme um aviso.
- Log opcional de metadados em `%LOCALAPPDATA%\MaestriniDev\logs\ai-calls-YYYYMMDD.jsonl` (rotação 5 MB × 3, desligado por padrão).
- Configuração em `%LOCALAPPDATA%\MaestriniDev\http-observability.json` (nível por categoria, limites, retenção), editável na janela.

### 4.4 Consolidação dos 7 clientes Ollama

`OllamaClient` único, com um `HttpClient` do gateway (`UseProxy=false`, `AllowAutoRedirect=false`):
- `ChatAsync(OllamaChatRequest, operation, ct)` e `EmbedAsync(...)`, `ListModelsAsync(...)`.
- Compartilha `ReadBoundedJsonAsync` (limite de bytes), mapeamento de erros (modelo não encontrado, 503 *busy*, recusa de conexão, `done_reason=length`), `PetOperationDeadline` e health-check em cache (**5 s**, resolve o convoy do R1).
- Cada serviço mantém seu prompt e seu parser de domínio; **só o transporte sai**. Mantém-se a sobrecarga `internal AskAsync(HttpClient, …)` para os testes de [PandaAi.Core](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Tests/PandaAi.Core/Program.cs).
- `FishTtsClient`: `SynthesizeAsync` devolve `ArtifactRef` (caminho, bytes, SHA-256). Retry com *backoff* e `Retry-After` em 429/5xx (máx. 3). Teto de 25 MiB por áudio. Chave lida do `SecretRegistry` (pré-requisito: proteger a chave com DPAPI, **S1**).

### 4.5 Aba "IA" no monitor (`WorkflowsWindow`)

- **Lista:** hora, fluxo (`pet.voice-turn #12`), operação, modelo, estado, TTFB, duração, tokens in/out, tokens/s, bytes.
- **Árvore por turno** (agrupar por `CorrelationId`), com a soma de tempo por etapa (transcrever 4,1 s → revisar 1,2 s → chat 2,8 s → TTS 1,9 s). Mostra onde o tempo vai.
- **Cabeçalho de métricas:** em andamento, taxa de erro, p50/p95 de latência por operação (janela de 15 min), tokens totais.
- **Detalhe:** headers (redigidos), `ErrorKind`, tentativas, preview (se o nível permitir) e artefatos (**Reproduzir** / **Abrir pasta** para os áudios do Fish).
- **Ações:** "Reexecutar no cliente API" (só quando houver corpo capturado, com confirmação), "Copiar como cURL (sem segredos)", "Ocultar sondas de saúde".
- **Dedupe com o proxy:** quando o proxy do sistema está ligado, a chamada do Fish aparece duas vezes (instrumentada + capturada). Mapear a porta de origem do cliente → PID (já existe `SystemNetworkMonitor.ReadConnections`); se o PID for o do app, marcar `Proxy · este app` e ocultar por padrão.
- **Desempenho da lista:** substituir o `ItemsSource =` a cada 350 ms por atualização incremental (preserva seleção e rolagem), com virtualização.

---

## 5. Montagem de chamadas

### 5.1 `CurlParser` v2

**Pipeline:** `texto → normalização → detecção de dialeto → tokenização → opções → HttpCallSpec + diagnósticos`.

1. **Normalização:** remove BOM, `$ `/`> `/`PS C:\>`, linhas de comentário `#`, e atribuições de ambiente iniciais. Aceita `curl`, `curl.exe`, `/usr/bin/curl`. Localiza o primeiro `curl` no texto se houver lixo antes. Se encontrar `curl` mais de uma vez (`--next` ou comandos encadeados), importa o primeiro e avisa.
2. **Dialetos** (autodetecção por heurística, com seletor manual "Bash / CMD / PowerShell"):

| Dialeto | Regras de leitura (somente leitura, sem avaliar nada) |
|---|---|
| Bash | aspas simples literais; aspas duplas com `\"`, `\\`, `\$`, `` \` ``; **`$'…'` ANSI-C** (`\n \t \r \\ \' \" \xHH \uHHHH \uHHHHHHHH \NNN`); continuação `\⏎` |
| CMD | `^` escapa o próximo caractere; `^⏎` continua; aspas duplas; `%%` → `%`; `\"` dentro de aspas |
| PowerShell | crase escapa; `` `⏎ `` continua; aspas simples (`''` = `'`); aspas duplas com `` `" `` e `""`; here-string `@' … '@` |

3. **Ainda rejeitado, mas com mensagem precisa:** expansão real (`$VAR`, `$(...)`, `` `cmd` `` em Bash fora de `$'…'`), pipes e redirecionamentos. A mensagem diz "linha 3, coluna 18: `$TOKEN` é uma variável de shell. Substitua pelo valor ou use `{{TOKEN}}`" (sem o valor). Opção "Converter `$VAR` em variável `{{VAR}}`".
4. **Tabela de opções** (ver [apêndice A](#a-opções-de-curl-suportadas-no-alvo)): flags curtas combinadas (`-sSL`) são expandidas; `--opt=valor` e `--opt valor`; `-XPOST`, `-H'a: b'`; abreviações únicas de opções longas (`--head`, `--data-u…`) só quando inequívocas.
5. **Saída:** `CurlParseResult { Spec, Warnings[], Errors[], Ignored[] }`. Cada item tem `{Code, OptionName, Line, Column, Length, Message, Suggestion}`. **Nunca contém o valor.**
6. **UX do import** (aba cURL):
   - Destaca o trecho problemático no próprio `CurlBox` (sublinhado vermelho/amarelo, tooltip com a mensagem).
   - Painel "O que foi entendido": tabela método/URL/headers/body/auth/opções.
   - Botões **Importar** (só com erros bloqueantes zerados), **Importar ignorando avisos**, **Copiar relatório** (sem segredos).
   - Importa *ao colar* (debounce 300 ms), sem precisar clicar.
7. **Escolha do tipo de body ao importar:** `Content-Type: application/json` → modo **JSON** (valida, formata, mostra posição do erro). `x-www-form-urlencoded` → **Form**. `-F` → **Multipart** (`@arquivo` vira parte de arquivo). `@arquivo` em `-d/--data-binary` → body **Binário/arquivo**, com caminho resolvido (relativo ao diretório de trabalho escolhido) e confirmação. Sem Content-Type e corpo parecendo JSON → pergunta.

### 5.2 `CurlExporter` (ida e volta)

- "Copiar como cURL" em **Bash**, **CMD** e **PowerShell**, escapando corretamente cada dialeto.
- Opção **redigir segredos** (padrão): troca token, senha e API key por `{{TOKEN}}`/`<redigido>`.
- Teste de propriedade: `Parse(Export(spec, d), d)` ≡ `spec` para todos os dialetos (§9).
- Usado também no monitor ("Copiar como cURL").

### 5.3 Builder de requisição (substitui as caixas de texto)

| Área | Hoje | Alvo |
|---|---|---|
| Parâmetros | texto com `%20` manual (C12) | **Tabela** `☑ chave | valor | descrição`; aceita espaço, acentos, `&` e `#`; codifica na hora; mostra a URL final codificada; modo "texto em massa" opcional |
| Headers | texto `Nome: Valor` | Tabela com autocompletar (`Content-Type`, `Accept`, `Authorization`, `User-Agent`…), valores comuns, aviso de duplicata e de `Content-Length`/`Host` ignorados; modo texto em massa |
| Body | combo + caixa | Abas **JSON** (validação ao digitar com linha/coluna, formatar, minificar), **Texto**, **Form** (tabela), **Multipart** (tabela com campos texto e *vários arquivos*), **Binário**, **GraphQL** (query + variáveis JSON) |
| Auth | Bearer/Basic/API Key | Mesmo, mais OAuth2 *client credentials* (fase de extras) e "herdar do ambiente" |
| Variáveis | não existem | `{{base_url}}`, `{{token}}`; **ambientes** (Dev/Prod); variáveis marcadas *Secret* guardadas com DPAPI; resolvidas só no envio; destaque das não resolvidas |
| Pré-visualização | não existe | Aba **"Requisição final"**: método, URL codificada, headers resolvidos (segredos mascarados com botão "mostrar"), tamanho do body, avisos (`GET` com body, JSON inválido, `Content-Type` ausente). Botão "Copiar como cURL" |
| Validação | só ao enviar | Painel de problemas ao vivo (lista clicável que leva ao campo) |
| Reutilização | lista "Salvas" | **Coleções** em pastas, duplicar, favoritos, **histórico** das últimas 100 chamadas enviadas (spec sem segredos + resumo da resposta) |
| Modelos de IA | não existem | Botão **"Modelos"**: Ollama (`/api/tags`, `/api/chat`, `/api/embed`), Fish TTS (`POST /v1/tts`, header `model`, auth Bearer e modo "baixar") pré-preenchidos com `{{OLLAMA_URL}}` e `{{FISH_KEY}}` |

### 5.4 Persistência e migração

- `requests.json` v1 (DPAPI) → **v2**: `Version=2`, `Collections[]`, `Environments[]`, `Calls[]` (`HttpCallSpec`), `History[]`.
- [NativeRequestStore](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/NativeRequestStore.cs) migra v1 → v2 ao ler: backup `requests.v1.bak`, depois grava atômico. Mantém o lock, a escrita atômica e o controle otimista.
- Corrige S7: ao carregar o formato antigo em texto puro, regrava já protegido.
- `ApiRequest` continua existindo como DTO de compatibilidade até o fim da Fase 5.

---

## 6. Download e saída de respostas

### 6.1 Problemas atuais

- Para salvar, o usuário precisa escolher o arquivo **antes** de enviar ([ApiWindow L70-L75](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ApiWindow.xaml.cs#L70-L75)). Se a resposta for binária, ele só descobre depois.
- Nome sempre `response.bin`; sem progresso; sem abrir pasta/arquivo.
- Limite fixo de 128 MiB ([NativeApiService L16](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/NativeApiService.cs#L16)).
- Binário não tem pré-visualização (o corpo some).
- O áudio do Fish é gravado numa pasta sem retenção e sem ligação com o monitor.

### 6.2 `ResponseSpool` (a chave da solução)

Toda resposta de `UserApi` e `Bridge` passa pelo **spool**: o corpo é escrito em streaming num arquivo temporário (`%LOCALAPPDATA%\MaestriniDev\Native\spool\<id>.part`), enquanto os primeiros bytes alimentam a pré-visualização na tela.

- **Memória constante**: nunca carrega o corpo inteiro (o preview de 1 MiB continua como hoje).
- O usuário decide depois: **Salvar como…**, **Salvar na pasta padrão**, **Abrir**, **Abrir pasta**, **Copiar caminho**. O arquivo não é copiado, é *movido* (`File.Move`) para o destino.
- Cota: 2 GiB no total, TTL de 24 h, limpeza na inicialização e ao fechar a janela. Por resposta: padrão 512 MiB (configurável até 4 GiB), com aviso antes de passar do limite em vez de falhar em silêncio.
- Resposta interrompida: `.part` mantido, com **Retomar** (`Range`) se houver `Accept-Ranges: bytes` e validador (`ETag`/`Last-Modified`).
- **SHA-256** e tamanho exibidos ao concluir. Opcional: comparar com um hash informado.

### 6.3 Nome do arquivo (`FileNameResolver`)

1. `Content-Disposition` (`filename*=UTF-8''…` tem prioridade sobre `filename=`).
2. Último segmento do path (sem query), decodificado.
3. `Content-Type` → extensão (`audio/mpeg→.mp3`, `audio/wav→.wav`, `image/png→.png`, `application/pdf→.pdf`, `application/json→.json`, `application/zip→.zip`, `text/csv→.csv`, …).
4. Fallback `resposta-AAAAMMDD-HHmmss.<ext|bin>`.

Sanitiza caracteres inválidos, nomes reservados do Windows (`CON`, `NUL`, …) e comprimento (≤ 200). Em colisão: `nome (1).ext`. Lembra a última pasta e oferece "Downloads\Maestrini" como padrão.

### 6.4 Modos de envio

| Botão | Comportamento |
|---|---|
| **Enviar** | Mostra a resposta; corpo vai ao spool; decisão de salvar depois |
| **Enviar e salvar** | Salva automaticamente na pasta padrão com o nome inferido, sem diálogo (a exigência atual de diálogo antes do envio some) |
| **Baixar** | `GET` direto para o spool, com barra de progresso (bytes/total, velocidade, ETA) e **Cancelar** |

Fecha o gap do `-o/-O/-J` do cURL: ao importar, essas opções ativam "Enviar e salvar" com o nome indicado.

### 6.5 Pré-visualização por tipo

| Tipo | Visualização |
|---|---|
| JSON | Árvore paginada atual ([JsonResponseTree](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/JsonResponseTree.cs)) + texto; `Pretty` em `Task.Run` para arquivos grandes (corrige o congelamento) |
| NDJSON / SSE (streaming) | Renderização incremental linha a linha (necessário para `stream=true` do Ollama) |
| XML / HTML / texto | Texto com charset correto; opção de indentar |
| Imagem | `BitmapImage` do spool |
| Áudio | Player (NAudio `MediaFoundationReader`, já usado no Pet): reproduzir/pausar, duração |
| PDF | Reaproveitar o visualizador de [GuitarTutorWindow.PdfPreview.cs](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/GuitarTutorWindow.PdfPreview.cs) (extrair para componente) |
| Binário genérico | Hexdump dos primeiros 4 KiB + tipo detectado por *magic bytes* (PNG, MP3/ID3, RIFF/WAVE, PDF, ZIP, OGG) |

### 6.6 Fish TTS e pasta de áudio

- `FishTtsClient` devolve `ArtifactRef` e o monitor mostra **Reproduzir / Abrir pasta**.
- **Retenção** (configurável): manter N dias / N MB; nunca apagar `welcome.mp3` nem arquivos "fixados" (flag em um `index.json` da pasta).
- Teto de 25 MiB por áudio e gravação em arquivo temporário seguido de `Move`, para não deixar MP3 truncado.

---

## 7. Reativação da pilha React/WebView2

### 7.1 Estado verificado

- `ReactWindow.cs`, `NativeHttpBridge.cs` e `Contracts\DesktopContracts.cs` estão em `Compile Remove` ([csproj L17](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Maestrini%20Dev.csproj#L17)); **nada instancia** `ReactWindow`; **`wwwroot` não existe**.
- Não encontrei **código-fonte de frontend** (`package.json`, `vite.config`, `*.tsx`) no workspace nem nas pastas irmãs que consegui listar. [DESKTOP_PROTOCOL.md](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/docs/DESKTOP_PROTOCOL.md) fala em "Vite" e "Coleções", então o frontend existiu em outro lugar (decisão **D1**).
- O bridge hoje: sem timeout, sem teto de corpo, corpo sempre como `string` (corrompe binários), `_pending` não thread-safe, headers multivalor achatados com `", "` (quebra `Set-Cookie`), sem registro no monitor (S4).

### 7.2 Plano

| Etapa | Tarefa |
|---|---|
| R0 | **Decidir D1** (onde está o frontend) e se a UI React substitui ou convive com o `ApiWindow` nativo |
| R1 | Remover o `Compile Remove` e **compilar sempre**; instanciar só por *feature flag* (`MAESTRINI_REACT=1` ou configuração) e por um tile novo `http-react`. Sem flag, nenhum risco para o usuário final |
| R2 | **Bridge v2** sobre o `HttpGateway`: categoria `Bridge`, mesmo monitor/redação, mesmo spool |
| R3 | **Contrato v2** ([DesktopContracts.cs](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Contracts/DesktopContracts.cs)): ver tabela abaixo; tipos TypeScript gerados do C# (ou JSON Schema) + teste de contrato |
| R4 | **Política de destino** para chamadas originadas do React: lista de hosts permitidos; primeira chamada a um host novo (ou HTTP/IP privado) pede confirmação nativa e lembra a escolha. O cliente **nativo** continua sem restrição (o usuário digitou a URL) |
| R5 | Endurecer o WebView2: DevTools só em Debug, menu de contexto desligado, `Content-Security-Policy` no host virtual (`default-src 'self'; connect-src 'none'`, para forçar o uso da ponte), mantendo a checagem de origem em `OnMessage` |
| R6 | Comandos de janela reservados (`window.open/close/activate`) só quando houver o gerenciador; até lá continuam `unsupported_command` |
| R7 | Atualizar `DESKTOP_PROTOCOL.md` (estado real) e adicionar a validação ao roteiro |

**Mudanças do contrato v2** (a versão sobe para `2`; frontend e host evoluem juntos, como o doc já exige):

| Comando | v1 | v2 |
|---|---|---|
| `http.send` | `bodyBase64`, resposta `body: string` | resposta com `bodyEncoding: "text" \| "base64" \| "spooled"`, `bodyBase64?`, `bodySpoolId?` (para binários e corpos grandes), `headers: [{name, value}]` (multivalor), `timeoutMs` (padrão 30 000, máx. 300 000), `maxBodyBytes` (teto 16 MiB inline) |
| `http.cancel` | igual | igual (+ confirmação de cancelamento) |
| `http.download` *(novo)* | — | `{spoolId, suggestedName}` → abre o `SaveFileDialog` **nativo** e move o arquivo; evento `http.progress {id, received, total}` |
| `http.event` *(novo)* | — | `chunk` para NDJSON/SSE |
| erros | 7 códigos | + `timeout`, `too_large`, `destination_denied`, `cancelled_by_user` |

### 7.3 Critérios de aceite

- Com a flag desligada, o executável é idêntico em comportamento ao atual.
- Com a flag ligada: GET e POST JSON, upload multipart, download binário com progresso, cancelamento e timeout; tudo aparece no monitor com `Category=Bridge`.
- Teste de contrato rejeita *payload* com tipo, versão ou `windowId` errados.

---

## 8. Fases, tarefas e critérios de aceite

Ordem pensada para **entregar valor logo** (cURL e download) e depois a infraestrutura. As fases 1 e 2 podem andar em paralelo.

| Fase | Foco | Esforço | Depende de |
|---|---|---|---|
| 0 | Baseline e rede de segurança | 1 d | — |
| 1 | cURL tolerante + montagem básica | 4–5 d | 0 |
| 2 | Gateway + observabilidade de IA | 6–8 d | 0 (e S1 da auditoria) |
| 3 | Download, spool e pré-visualização | 4–5 d | 2 (gateway) |
| 4 | Aba "IA" do monitor (+ 4b processos) | 4–5 d | 2 |
| 5 | Builder, variáveis, coleções, histórico | 6–8 d | 1, 3 |
| 6 | Reativação React/bridge v2 | 4–6 d + frontend | 2, 3 |
| 7 | Extras (importadores, exportadores, OAuth2) | opcional | 5 |

### Fase 0 — Baseline (1 d)
- [ ] Criar `Tests/HttpFlow.Core/CurlCorpus/` com ≥ 60 comandos reais, cada um com o resultado esperado (`spec.json` ou código de diagnóstico). Registrar a **taxa atual de aceitação** (esperado: baixa), para provar a melhoria.
- [ ] Teste de caracterização do `NativeApiService` (redirect, limites, `SaveResponse`), para refatorar sem regressão.
- [ ] Criar `http-observability.json` e a *feature flag* `MAESTRINI_HTTP_V2`.
- **Aceite:** `dotnet run --project Tests/HttpFlow.Core` verde; corpus rodando e medindo.

### Fase 1 — cURL e montagem básica (4–5 d)
- [ ] `CurlTokenizer` (3 dialetos, `$'…'`, here-strings) + testes de *fuzz* (não pode lançar exceção não tratada nem travar).
- [ ] `CurlOptions` (tabela de opções, flags combinadas) e `CurlDiagnostics` (posição, sem valores).
- [ ] `CurlParser` v2 devolvendo `CurlParseResult`; manter `CurlImporter.Parse` como *wrapper* para os testes atuais.
- [ ] UI da aba cURL: destaque no texto, painel "o que foi entendido", importar ao colar, seletor de dialeto.
- [ ] Editor de parâmetros que **codifica sozinho** (corrige C12) e mostra a URL final.
- [ ] Body JSON ao importar (C11), com validação e posição do erro.
- [ ] `-X GET` com corpo e `-G` aceitos com aviso (C7).
- **Aceite:** ≥ 95% do corpus; nenhum erro sem posição; nenhum valor de segredo em mensagens (teste de *snapshot* verifica).

### Fase 2 — Gateway e observabilidade (6–8 d)
- [ ] **Pré-requisito S1:** proteger `FishAudio.ApiKey` com DPAPI, gravação atômica do `pipeline-config.json` e falha explícita no `Load` (R3).
- [ ] `CallLog`, `CallRecord`, `ObservingHandler`, `TeeContent`, `Redactor`, `SecretRegistry`.
- [ ] `HttpGateway` com *handlers* nomeados (`user`, `ollama`, `fish`, `bridge`). Extrair, sem reescrever, a lógica de redirect e limites de `NativeApiService`.
- [ ] `OllamaClient` + migrar os 7 serviços um a um (um PR por serviço, testes de PandaAi.Core a cada passo). Health-check em cache de 5 s; remover o pré-aquecimento incondicional do `App.OnStartup` (R1) ou torná-lo configurável.
- [ ] `FishTtsClient` com retry/backoff, teto de tamanho e artefato.
- [ ] `WorkflowRun` em `PetVoiceWindow` (início/fim do turno).
- [ ] `ApiTrafficMonitor` e `NativeApiService` viram fachadas.
- **Aceite:** 100% das chamadas HTTP de IA geram `CallRecord`; `grep new HttpClient` fora de `Services/Http` retorna só testes; nenhum segredo conhecido aparece em registros (teste com a chave do Fish injetada).

### Fase 3 — Download, spool e pré-visualização (4–5 d)
- [ ] `ResponseSpool`, cota/TTL/limpeza, `FileNameResolver`, `MediaTypes`.
- [ ] `DownloadService` (progresso, cancelar, `.part`, `Range`, SHA-256).
- [ ] Botões **Enviar / Enviar e salvar / Baixar**; **Salvar como…** após a resposta; abrir arquivo/pasta.
- [ ] Previews: imagem, áudio, PDF (extrair componente), hexdump, NDJSON/SSE; `Pretty` fora da thread de UI.
- [ ] Fish: retenção da pasta de áudio e fixar arquivos.
- **Aceite:** baixar 1 GiB sem passar de ~150 MB de memória do processo; cancelar remove o `.part` (ou mantém, se "retomar"); `Content-Disposition` com acento resolve o nome correto.

### Fase 4 — Aba "IA" do monitor (4–5 d)
- [ ] Aba IA com lista, árvore por turno, métricas p50/p95, detalhe, artefatos.
- [ ] Atualização incremental (sem recriar `ItemsSource`).
- [ ] Dedupe com o proxy por PID.
- [ ] **4b:** `AiOperationScope` em `PetProcessRunner`, `WhisperTranscriptionService`, `WslStemSeparationService`, `WslMusicAnalysisService`, `BeatThisWorker`, `MusicPythonWorker`.
- [ ] Configurações (nível por categoria, limites, log JSONL opcional) e faixa "Captura completa ativa".
- **Aceite:** um turno completo do Pet aparece como uma árvore (Whisper → revisão → chat → TTS) com tempos que somam o total percebido.

### Fase 5 — Builder, variáveis, coleções (6–8 d)
- [ ] `HttpCallSpec` + migração v1→v2 com backup; tabelas Params/Headers/Form/Multipart; abas de body; "Requisição final"; painel de problemas.
- [ ] Ambientes e variáveis (segredos com DPAPI, registrados no `SecretRegistry`).
- [ ] Coleções, histórico (100), duplicar, favoritos.
- [ ] `CurlExporter` (3 dialetos) + testes de ida e volta.
- [ ] Modelos de IA (Ollama/Fish).
- [ ] Revisar o tile `collections` → `ConsoleWindow`.
- **Aceite:** montar uma chamada Fish TTS completa em < 30 s usando o modelo; `Parse(Export(x)) == x` em todo o corpus.

### Fase 6 — React/bridge v2 (4–6 d + frontend)
Etapas R0–R7 da [seção 7](#7-reativação-da-pilha-reactwebview2).

### Fase 7 — Extras (opcional)
Importar `fetch(...)` (Chrome "Copy as fetch"), HAR (uma entrada), Postman v2.1, OpenAPI; gerar `HttpClient` C#/PowerShell/Python; OAuth2 *client credentials*; *assertions* simples (status, JSONPath); fila de downloads.

### Rollback
Cada fase fica atrás de `MAESTRINI_HTTP_V2` até a Fase 5. As fachadas permitem desligar o gateway e voltar ao caminho antigo por configuração. A migração do `requests.json` mantém `.v1.bak`.

---

## 9. Testes

Base existente: [HttpFlow.Core](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Tests/HttpFlow.Core/Program.cs) (console + Kestrel local) e [PandaAi.Core](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Tests/PandaAi.Core/Program.cs). Mesmo padrão, sem introduzir framework novo.

| Área | Testes |
|---|---|
| Corpus cURL | 60+ casos em arquivos: Chrome bash/cmd, Firefox, Postman, curl.se, Fish, Ollama, `-sSL`, `$'…'`, `-F`, `@arquivo`, `-G`, URL sem esquema, `$ ` no início. Resultado esperado por caso |
| Propriedade | `Parse(Export(spec, dialeto)) == spec` para os 3 dialetos; fuzz do tokenizador (sem exceção inesperada, sem loop infinito, limite de tempo) |
| Segredos | Teste de *snapshot*: erros do parser, `CallRecord`, exportações e logs **não contêm** token/senha/ApiKey injetados |
| Observabilidade | `ObservingHandler`: estados, TTFB, contagem de bytes com *streaming*, `Interrupted` quando o stream é descartado, `ErrorKind` para recusa/timeout/reset, métricas Ollama extraídas de JSON real, correlação via `AsyncLocal` |
| Gateway | Redirect (inclui 307/308 com corpo de arquivo, corrigindo R5), limites, timeout padrão, `UseProxy=false` do Ollama |
| Download | Content-Disposition (`filename*`), colisão de nomes, nomes reservados, cancelar, `Range`/retomar, cota/TTL, limite por resposta, SHA-256 |
| Persistência | Migração v1→v2 (com `.bak`), controle otimista, formato antigo em texto puro regravado protegido |
| Bridge | Contrato v2 (versão/janela/tipo inválidos), thread-safety de `_pending`, timeout, `too_large`, binário em base64, política de destino |
| UI (manual) | Roteiro em `docs/` para destaque de erros no `CurlBox`, preview de áudio/imagem/PDF, progresso de download e a aba IA |

---

## 10. Riscos e decisões em aberto

| ID | Decisão / risco | Recomendação |
|---|---|---|
| **D1** | Onde está o código do frontend React? Não o encontrei. | Se não existir mais, **adiar a Fase 6** e investir nas fases 1–5 (o cliente nativo já resolve a dor atual). Se existir, apontar o caminho |
| **D2** | Nível padrão de captura de corpo de IA | `Metadata`. Prompts carregam sua voz transcrita; `Preview`/`Full` só por escolha |
| **D3** | Limite por download | 512 MiB padrão, 4 GiB máximo configurável |
| **D4** | `-k/--insecure` do cURL | **Não** ativar sozinho. Importar com aviso e exigir a opção explícita "Ignorar certificado" por chamada, com faixa vermelha no resultado. Hoje o cliente mantém a validação TLS ativa |
| **D5** | Log persistente de metadados de IA | Desligado por padrão |
| **D6** | "Reativar tudo" inclui o `Cubo3D`? | Assumi que **não** (sem relação com HTTP) |
| R-1 | Migrar 7 serviços pode mudar comportamento sutil (timeouts, mensagens) | Um PR por serviço, mantendo as sobrecargas `internal` e os testes de `PandaAi.Core` |
| R-2 | Dedupe por PID depende da tabela TCP (amostra de 1 s) | Marcar como "provável"; nunca descartar registro, só ocultar por filtro |
| R-3 | `TeeContent` mal feito pode quebrar *streaming* ou dobrar memória | Teste dedicado com NDJSON lento e corpos de 100 MiB |
| R-4 | Redação por regex dá falso positivo/negativo | `SecretRegistry` (igualdade exata) como segunda camada; revisar a lista a cada nova API integrada |
| R-5 | Testes compilam os `.cs` do app por *link* | Atualizar `HttpFlow.Core.Tests.csproj` a cada arquivo movido/criado |

---

## 11. Apêndices

### A. Opções de cURL suportadas no alvo

| Opção | Tratamento |
|---|---|
| `-X/--request`, `--url`, URL posicional | Suportado. URL sem esquema: assume `http://` (como o cURL) com aviso |
| `-H/--header` | Suportado. `-H 'X:'` (remoção) → aviso, header removido do spec |
| `-d/--data/--data-raw/--data-binary/--data-ascii` | Suportado; várias ocorrências concatenadas com `&`; `@arquivo` → body de arquivo (com confirmação); detecção JSON/Form pelo `Content-Type` |
| `--data-urlencode` | Suportado (`nome=valor`, `=valor`, `nome@arquivo`) |
| `-F/--form`, `--form-string` | Suportado → Multipart (`@arquivo`, `;type=`, `;filename=`) |
| `-G/--get` | Move `-d` para a query |
| `-I/--head` | `HEAD` |
| `-u/--user`, `--basic`, `--oauth2-bearer` | Suportado (`-u` sem senha → aviso e campo vazio) |
| `-b/--cookie`, `-A/--user-agent`, `-e/--referer` | Viram headers |
| `--json` | `Content-Type`/`Accept: application/json` + body |
| `-L/--location`, `--max-redirs` | Seguir redirecionamentos / limite |
| `-m/--max-time`, `--connect-timeout` | Timeouts |
| `-o`, `-O`, `-J` | Ativam "Enviar e salvar" (nome indicado / inferido) |
| `--compressed`, `-s`, `-S`, `-i`, `-v`, `-f`, `-g`, `--http1.1`, `--http2` | Aceitos; efeitos tratados pela UI ou ignorados **com nota** |
| `-k/--insecure` | **Aviso**; não ativa (ver D4) |
| `-x/--proxy`, `--cacert`, `--cert`, `--key`, `--retry`, `-T`, `--next` | Aviso "não suportado" (com o nome da opção e a posição); importa o restante |
| Qualquer outra | Aviso `unknown-option` com nome e posição; **não** aborta |

### B. Exemplo de mensagem de diagnóstico (alvo)

```
⚠ Linha 2, coluna 3 — opção -k (--insecure) ignorada. A validação TLS permanece ativa.
   Se o servidor usa certificado autoassinado, ative "Ignorar certificado" na aba Opções.
✖ Linha 5, coluna 20 — "$TOKEN" é uma variável de shell e não pode ser avaliada.
   Troque pelo valor, ou clique em "Converter $VAR em {{VAR}}".
✓ Entendido: POST https://api.fish.audio/v1/tts · 2 headers · body JSON (184 bytes) · Auth Bearer
```

### C. Esquema alvo de `requests.json` v2 (antes do envelope DPAPI)

```json
{
  "version": 2,
  "environments": [{ "id": "…", "name": "Dev", "variables": [{ "key": "OLLAMA_URL", "value": "http://127.0.0.1:11434", "secret": false }] }],
  "collections": [{ "id": "…", "name": "IA local", "calls": ["…"] }],
  "calls": [{ "id": "…", "name": "Ollama · chat", "method": "POST", "url": "{{OLLAMA_URL}}/api/chat",
              "query": [], "headers": [{ "key": "Content-Type", "value": "application/json", "enabled": true }],
              "auth": { "type": "none" }, "body": { "type": "json", "text": "{…}" },
              "options": { "timeoutMs": 120000, "followRedirects": false } }],
  "history": []
}
```

### D. Mapa de arquivos

| Ação | Arquivo |
|---|---|
| **Criar** | tudo em `Services/Http/**` (seção 3.3); `Tests/HttpFlow.Core/CurlCorpus/**`; `docs/HTTP_OBSERVABILIDADE.md` (guia de uso, ao final da Fase 4) |
| **Refatorar (fachada)** | `Services/NativeApiService.cs`, `Services/ApiTrafficMonitor.cs`, `Services/CurlImporter.cs`, `Services/QueryParameterEditor.cs` |
| **Migrar** | os 7 serviços de IA da tabela 4.1; `Services/PetAi/FishAudioTtsService.cs`; `Services/PetAi/OllamaRuntimeService.cs`; `Services/PetAi/PetProcessRunner.cs` |
| **Alterar UI** | `Windows/ApiWindow.xaml(.cs)`, `Windows/WorkflowsWindow.xaml(.cs)`, `Windows/PetVoiceWindow.xaml.cs` (só `WorkflowRun`) |
| **Persistência** | `Services/NativeRequestStore.cs`, `Services/PetAi/PetAiPipelineConfig.cs` (S1/R3) |
| **Reativar** | `ReactWindow.cs`, `NativeHttpBridge.cs`, `Contracts/DesktopContracts.cs`, `Maestrini Dev.csproj` (remover `Compile Remove`), `docs/DESKTOP_PROTOCOL.md` |
| **Testes (csproj)** | `Tests/HttpFlow.Core/HttpFlow.Core.Tests.csproj` (novos `Compile Include` por *link*) |

### E. Ordem sugerida do primeiro sprint (2 semanas)

1. Fase 0 (1 d).
2. Fase 1 inteira (5 d): resolve a dor imediata do cURL.
3. Início da Fase 2 (S1 + `CallLog` + `ObservingHandler` + `OllamaClient` com o primeiro serviço migrado, `PetChatService`) (4 d).
4. Demo: importar o cURL do Fish (cmd e bash) e ver, no monitor, o `pet.chat` com tokens e duração.
