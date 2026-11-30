# Planejamento 2 — Captura Musical (44.1 kHz) e Tutor Ollama + Voz Panda

> **Escopo:** Capturar áudio de violão no Windows via `NAudio` sem quebrar o pipeline de voz/Whisper (16 kHz), enriquecer deterministicamente os dados musicais e conectar ao Ollama local (`qwen3:4b`) + voz do Panda (`WslPiperVoice`).  
> **Localização alvo:** `Services/MusicTutor/` e `Tests/MusicTutor.Core/`.

---

## 1. Princípios de Arquitetura (Herdados de `Services/PetAi/`)

1. **Não alterar `AudioRecorderService` (16 kHz / Whisper):** o gravador atual em `Services/PetAi/AudioRecorderService.cs` é otimizado para fala e possui testes próprios em `Tests/PandaAi.Core/`. A captura musical deve ser um serviço dedicado em `Services/MusicTutor/`.
2. **Matemática e teoria determinísticas fora do LLM:** cálculo de `cents`, erro de oitava, direção da tarraxa (`apertar_tarraxa` / `afrouxar_tarraxa`), suavização de segmentos de acordes e estimativa básica de tonalidade/graus devem ser feitos em C# antes de chamar o Ollama.
3. **Resiliência HTTP e de processo:** seguir estritamente o endurecimento de `PetChatService.cs` (`UseProxy = false` no `SocketsHttpHandler`, `127.0.0.1:11434`, `stream = false`, `think = false`, `temperature = 0`, JSON Schema estrito, limite de 8 KiB entrada / 256 KiB saída e `PetOperationDeadline`).

---

## 2. Componentes a Implementar em `Services/MusicTutor/`

### 2.1 `MusicAudioCaptureService.cs`
- **Formato:** `WaveFormat(44100, 16, 1)` (44.1 kHz, 16-bit, mono PCM) usando `NAudio.Wave.WaveInEvent`.
- **Segurança de gravação:** reutilizar o mesmo padrão de escrita atômica (`*.wav.tmp` → `Publish()`) e limite de duração (ex.: 5 minutos para trechos musicais) inspirado em `RecordingWaveFile` / `PcmRecordingLimit`.
- **Eventos expostos para UI:**
  - `Action<double>? AudioLevelChanged` (nível RMS/pico normalizado para medidor visual e detecção de silêncio).
  - `Action<ReadOnlyMemory<short>>? PcmFrameCaptured` (gancho pronto para futura evolução ao vivo na Fase 4).
- **Tratamento da quirk do NAudio 2.2.1:** manter proteção `_receivedFirstBuffer` + timeout de primeiro buffer observada em `AudioRecorderService.cs`.

### 2.2 `MusicSessionSummarizer.cs` (Enriquecimento Determinístico)
Transforma `MusicAnalysisResult` (vindo de `WslMusicAnalysisService.AnalyzeWavAsync`) em um resumo compacto `MusicTutorSessionPayload`:
- **Afinação (`afinacao_cordas`):** aplica `GuitarTuningCalculator.Evaluate(...)` nos frames válidos de `SwiftF0`/`PESTO`, sinalizando `possible_octave_error` quando aplicável.
- **Acordes (`sequencia_acordes`):**
  - Remove segmentos muito curtos abaixo do limiar calibrado na Etapa 1 (ex.: `< 250 ms`), mesclando vizinhos iguais.
  - Seleciona o motor primário (ex.: `btc` ou `chordino` conforme validação da Etapa 1) e anexa observação se houver divergência relevante entre os dois motores.
  - Calcula estatísticas simples (duração média por acorde, trocas mais lentas, tonalidade candidata e graus romanos aproximados para tríades diatônicas).
- **Orçamento de payload:** garante serialização JSON compacta bem abaixo do limite de 8 KiB do Ollama.

### 2.3 `MusicTutorChatService.cs`
- Reaproveita `PetChatConfiguration.Read(Environment.GetEnvironmentVariable)` (`MAESTRINI_OLLAMA_MODEL`, `MAESTRINI_OLLAMA_PORT`, `MAESTRINI_OLLAMA_TIMEOUT_SECONDS`).
- **System prompt especializado:** tutor didático de violão em português brasileiro; proibido recalcular cents ou inverter `acao_mecanica` já fornecida no JSON.
- **JSON Schema estrito (`format`):**
  ```json
  {
    "resumo": "string (max 600)",
    "dicas_afinacao": ["string"],
    "analise_harmonica": "string (max 1200)",
    "exercicio_sugerido": "string (max 800)",
    "fala_curta_panda": "string (max 400)"
  }
  ```
- O campo `fala_curta_panda` alimenta diretamente `WslPiperVoice.SynthesizeAsync(...)` + `PiperPlaybackSession` para o Panda falar a orientação sem ler tabelas longas.

---

## 3. Suíte de Testes Unitários (`Tests/MusicTutor.Core/`)

Criar um projeto console de testes seguindo o padrão exato do repositório (sem xUnit/NUnit) e adicioná-lo a `Tests/Run-Validation.ps1`:
- **`GuitarTuningCalculatorTests`:**
  - `E2` exata (`82.41 Hz` → `0.0 cents`, `"ok"`, `"manter"`).
  - `E2` baixa (`81.90 Hz` → `~ -10.7 cents`, `"ligeiramente_baixo"`, `"apertar_tarraxa"`).
  - Erro de oitava (`164.82 Hz` esperado `E2` → `PossibleOctaveError == true`).
- **`MusicSessionSummarizerTests`:**
  - Filtro de flicker (segmentos `< 250 ms` removidos e adjacentes idênticos fundidos).
  - Payload final respeita teto de 8 KiB UTF-8.
- **`WslMusicAnalysisServiceTests`:**
  - Desserialização do JSON `schema_version: "1.0"` (sucesso, warnings parciais, JSON malformado, saída vazia).
- **`MusicTutorChatServiceTests`:**
  - Testes com `HttpMessageHandler` fake (sem Ollama real): valida JSON Schema, rejeição de `tool_calls`, HTTP 404/503, timeout e preservação de `UseProxy = false`.

---

## 4. Critérios de Conclusão desta Etapa

- [ ] Gravação de violão em `44.1 kHz` mono validada via `PreparedWaveInput.OpenForTranscription` → `WslMusicAnalysisService`.
- [ ] `MusicTutorChatService` recebendo JSON compacto e retornando feedback estruturado em `< 10 s` no `qwen3:4b`.
- [ ] Panda falando `fala_curta_panda` via `WslPiperVoice` + `PiperPlaybackSession` com animação sincronizada no `PetWindow`.
- [ ] `Tests/Run-Validation.ps1` passando com `MusicTutor.Core.Tests.csproj` incluído.

