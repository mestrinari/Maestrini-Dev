# Planejamento 3 — Janela WPF (`GuitarTutorWindow`) e Integração no `Panda`

> **Escopo:** Criar uma janela dedicada no WPF (`Windows/GuitarTutorWindow.xaml(.cs)`) para o Tutor de Violão, integrada ao ciclo de vida do `PetWindow` sem sobrecarregar `PetVoiceWindow`.  
> **Pré-requisito:** Etapas 1 (validação CLI) e 2 (`MusicAudioCaptureService`, `MusicSessionSummarizer`, `MusicTutorChatService`) concluídas.

---

## 1. Diretrizes de UI e Integração no Ecossistema `Panda`

- **Janela separada de `PetVoiceWindow`:** `PetVoiceWindow` já possui uma máquina de estados complexa (microfone, Whisper local/WSL, Ollama de tarefas, Piper, SAPI e fechamento diferido). Criar `Windows/GuitarTutorWindow.xaml(.cs)` mantém responsabilidades isoladas.
- **Tema e estilo:** usar `Resources/NativeTheme.xaml` (já carregado em `App.xaml`) para manter identidade visual coerente com o aplicativo.
- **Suporte opcional a Picture-in-Picture:** compatível com `Services/WindowPip.cs` (`WindowPip.Enabled="True"`, atalho `Ctrl+Alt+P`) para deixar apenas o visor do afinador sempre visível no canto da tela enquanto lê cifra/tablatura.

---

## 2. Estrutura da `GuitarTutorWindow` (3 Abas + Barra de Captura)

### Cabeçalho Fixo (Controles de Áudio)
- Seletor de dispositivo de entrada (`ComboBox` alimentado por `MusicAudioCaptureService.GetInputDevices()`) + botão **Atualizar**.
- Botões: **Gravar Violão**, **Parar**, **Abrir WAV**, **Analisar**, **Cancelar**.
- Medidor de nível de entrada (VU bar ligada a `AudioLevelChanged`) + `StatusText` no rodapé.
- Toggle de modo: `Somente Afinação` | `Acordes` | `Completo (Afinação + Acordes)`.

### Aba 1 — Afinador (Camada 1: `SwiftF0` + `PESTO`)
- Indicador visual da corda detectada (`E2 A2 D3 G3 B3 E4`) ou seleção manual de corda-alvo.
- Barra/agulha de desvio em **cents** (`-50` ← `0` → `+50`) com faixa verde em `±5 cents`.
- Seta mecânica clara: **Apertar tarraxa** / **Afrouxar tarraxa** / **Afinada**, além de alerta explícito caso `PossibleOctaveError == true`.
- Tabela comparativa discreta (`SwiftF0` vs. `PESTO`: `Hz`, `confiança`, `latência ms`).

### Aba 2 — Acordes e Harmonia (Camada 2: `Chordino` + `BTC-170`)
- Linha do tempo / chips horizontais dos acordes filtrados (`chord`, `start` → `end`).
- Seletor de comparação lado a lado: `Motor Principal` vs. `Chordino` vs. `BTC (170 classes)`.
- Resumo rápido: tonalidade candidata e lista de acordes distintos encontrados no trecho.

### Aba 3 — Tutor Panda (Camada 3: `Ollama` + `Piper TTS`)
- Botão **Pedir Feedback ao Panda** (envia `MusicTutorSessionPayload` ao `MusicTutorChatService`).
- Exibição estruturada dos 4 blocos retornados pelo JSON Schema:
  1. Resumo geral
  2. Ajustes de afinação
  3. Leitura harmônica
  4. Exercício sugerido
- Controles de voz: **Ouvir Panda** (`WslPiperVoice` + animação no `PetWindow`) e **Parar Voz**, reutilizando `PiperPlaybackSession`.

---

## 3. Pontos de Integração no Código Existente

1. **`Windows/PetWindow.xaml.cs` — Menu de Contexto:**
   - Adicionar entrada `"🎸 Tutor de Violão"` em `BuildContextMenu()` chamando `AbrirOuFocarJanela<GuitarTutorWindow>()`.
   - Opcional futuro: atalho na barra/cubo principal (`MainWindow.xaml` / `Module_Click` tag `"guitar-tutor"`).
2. **`Windows/PetWindow.xaml.cs` — Fechamento Seguro (`CloseApplication()`):**
   - Implementar `Task<bool> RequestCloseAsync()` e `OnClosing` diferido na `GuitarTutorWindow` (mesmo padrão de `PetVoiceWindow` e `TaskNoteWindow`).
   - Incluir `GuitarTutorWindow` no loop de drenagem de `CloseApplication()` para cancelar análises WSL/Ollama, parar gravação NAudio e liberar `PiperPlaybackSession` antes de `application.Shutdown()`.
3. **Máquina de Estados e Cancelamento:**
   - Garantir que iniciar gravação, abrir WAV, rodar análise WSL ou consultar Ollama sejam mutuamente exclusivos por `_operation` (`CancellationTokenSource`), prevenindo condições de corrida na UI.

---

## 4. Evolução Planejada (Fase 4 — Tempo Real < 50 ms)

Após a UI offline/por trecho estar sólida e validada:
- **Afinador em tempo real no Windows:** adicionar `Microsoft.ML.OnnxRuntime` ao `Maestrini Dev.csproj` e extrair o grafo ONNX do `SwiftF0` para inferência direta no callback `PcmFrameCaptured` (sem cruzar a fronteira do WSL a cada frame, atingindo < 20–30 ms).
- **Acordes em tempo real (opcional):** subir um worker persistente no WSL (`Tools/MusicAudio/daemon_music.py` via NDJSON em `stdin`/`stdout`) mantendo `BTC` e `Chordino` pré-carregados em memória para janelas deslizantes de 1,5 s sem cold-start.

---

## 5. Critérios de Conclusão desta Etapa

- [ ] `GuitarTutorWindow` abre pelo menu do Panda, grava/carrega WAV e exibe resultados das 3 abas sem travar a thread de UI.
- [ ] Cancelamento em voo (fechar janela durante análise WSL ou consulta ao Ollama) finaliza processos `wsl.exe` filhos sem processos órfãos.
- [ ] Modo PiP (`Ctrl+Alt+P`) funcional para uso prático com violão no colo.
- [ ] Publicação limpa (`.\Tests\Run-Validation.ps1 -Configuration Release -CleanPublish`) validando cópia de `Tools/MusicAudio/analyze_music.py`.

