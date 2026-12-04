# Auditoria Técnica e Plano de Correção de Bugs — Projeto Panda (`Maestrini Dev`)

> **Commit auditado:** `0df3892` (`panda-mesa-sessao-marcadores-exportacao`)  
> **Ambiente:** `.NET 10` WPF (`net10.0-windows`) + Workers Python em WSL2 (`Tools/MusicAudio/`)  
> **Working tree na auditoria:** limpa (`git status --short` vazio)  
> **Escopo:** Auditoria estática e de arquitetura sobre Mesa de Som de Stems, Separação de Guitarras/Timbres (BANQUET/Demucs), IA Musical, Partitura (MusicXML/PDF), Ritmo, Base de Conhecimento (RAG/LLM), Rede, Ferramentas e Infraestrutura WPF.

---

## 1. Estado Atual do Projeto e Linha de Base (Baseline)

O repositório compila sem avisos ou erros e todas as suítes de testes executadas na auditoria passaram com `exit code 0`:

| Verificação | Comando / Escopo | Resultado |
| :--- | :--- | :--- |
| Build principal | `dotnet build "Maestrini Dev.csproj" --no-restore -p:OutDir="$env:TEMP\panda-audit-bin\"` | **PASS** (`0 Aviso(s)`, `0 Erro(s)`) |
| MusicTutor Core | `Tests/MusicTutor.Core/MusicTutor.Core.Tests.csproj` | **PASS** (`exit code 0`) |
| MusicRhythm Core | `Tests/MusicRhythm.Core/MusicRhythm.Core.Tests.csproj` | **PASS** (`exit code 0`) |
| PandaAi Core | `Tests/PandaAi.Core/PandaAi.Core.Tests.csproj` | **PASS** (`exit code 0`) |
| TaskNotes (WPF) | `Tests/TaskNotes/TaskNotes.Tests.csproj` (`-p:OutDir="$env:TEMP\panda-audit-tasknotes\"`) | **PASS** (`479 checks`, `exit code 0`) |

### Pontos estruturais verificados sem defeitos
- **`Maestrini Dev.csproj` (`ValidateWindowsPublishLayout`, linhas 40–64):** Todos os 10 scripts Python esperados em `RequiredPublishFile` (incluindo `separate_guitar_timbres.py` e `separate_guitar_banquet.py`) existem em `Tools/MusicAudio/` e são empacotados via `Tools\MusicAudio\*.py`; os 8 PNGs de `assets\Panda\super-panda\*.png` e `Tools\Formatter\format.mjs` também estão presentes. (`setup_banquet_wsl.sh` é script manual de setup e não é referenciado em C#.)
- **Chamadas assíncronas na `GuitarTutorWindow`:** `RecordAudioRunInKnowledgeAsync` e `RegisterStemLinksAsync` são devidamente aguardados com `await` (sem chamadas *fire-and-forget* `_ =`).
- **Pipes base em `Services/PetAi/`:** Leitura concorrente de `stdout`/`stderr` em `PetProcessRunner` usa `Task.WhenAll` sem deadlock clássico de buffer cheio, exceto pela política de limite de bytes no `stderr` tratada em `BUG-02`.

Como a base compila e os testes unitários atuais passam, os **25 bugs catalogados** abaixo concentram-se em condições de corrida, ciclo de vida de janelas/recursos, DSP, notação musical, ignorância silenciosa de parâmetros, persistência concorrente e defeitos visuais de UI.

### Resumo por Severidade e Subsistema

| Subsistema | Crítica | Alta | Média | Baixa | Total |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **A. Mesa de Som de Stems & Separação** | 0 | 2 | 4 | 2 | **8** |
| **B. IA Musical, Partitura, Ritmo & RAG** | 0 | 4 | 5 | 1 | **10** |
| **C. Infraestrutura WPF, Rede, Ferramentas & Temas** | 1 | 1 | 3 | 2 | **7** |
| **Total Geral** | **1** | **7** | **12** | **5** | **25** |

---

## 2. Índice Rápido de Bugs

| ID | Sev. | Subsistema | Arquivo(s) Principal(is) | Resumo do Problema |
| :--- | :--- | :--- | :--- | :--- |
| [BUG-01](#bug-01) | Crítica | Infra WPF | `PetWindow.xaml.cs`, `WorkflowsWindow.xaml.cs`, `ConsoleWindow.xaml.cs` | `Application.Shutdown()` ignora `Closing` e deixa proxy do sistema, certificado CA e `pktmon` órfãos — **Corrigido (Etapa 1)** |
| [BUG-02](#bug-02) | Alta | Stems / PetAi | `PetProcessRunner.cs`, `separate_stems.py` | Limite rígido de 64 KiB no `stderr` aborta Demucs (e workers com `includeErrorDetail = false`) — **Corrigido (Etapa 1)** |
| [BUG-03](#bug-03) | Alta | Stems / DSP | `StereoGuitarSeparation.cs` | Cancelamento total de fase (notch de $-\infty\text{ dB}$) na frequência de corte no modo Timbre — **Corrigido (Etapa 2)** |
| [BUG-04](#bug-04) | Alta | IA Musical | `analyze_music.py` | `highpass_cutoff_hz` via `--config-json` é ignorado por valor default capturado na definição — **Corrigido (Etapa 3)** |
| [BUG-05](#bug-05) | Alta | RAG / Storage | `MusicKnowledgeStore.cs`, `MusicKnowledgeBaseWindow.xaml.cs` | Race conditions de escrita e `.tmp` fixo sem lock nem cancelamento no modal — **Corrigido (Etapa 4)** |
| [BUG-06](#bug-06) | Alta | Ritmo | `RhythmAnalyzer.cs`, `ScoreTimeline.cs` | `FixedPulsesPerBar` $\notin \{3,4,6\}$ descarta mapa de tempo (cai para 120 BPM) e `6` triplica BPM — **Corrigido (Etapa 3)** |
| [BUG-07](#bug-07) | Alta | Partitura PDF | `SheetMusicPdfExporter.cs` | Acidentes ocorrentes vazam entre oitavas diferentes no mesmo compasso — **Corrigido (Etapa 3)** |
| [BUG-08](#bug-08) | Alta | Rede / API | `NativeApiService.cs` | `SendWithRedirectsAsync` reenvia `StreamContent` já consumido em redirects 307/308 — **Já coberto / Falso positivo (.NET 10)** |
| [BUG-09](#bug-09) | Média | Stems / Cache | `WslStemSeparationService.cs`, `StageArtifactStore.cs` | Cache JSON corrompido ou inacessível derruba `SeparateCachedAsync` em vez de regerar — **Corrigido (Etapa 2)** |
| [BUG-10](#bug-10) | Média | Mesa / DSP | `StemMixer.cs` | Amostras `NaN`/`Infinity` em WAV 32-bit float corrompem saída e burlam `ReportPeak` — **Corrigido (Etapa 2)** |
| [BUG-11](#bug-11) | Média | Mesa / Playback | `BufferedStemPlayback.cs` | Race condition no EOF gera falso *underrun* e injeta bloco extra de silêncio — **Corrigido (Etapa 2)** |
| [BUG-12](#bug-12) | Média | Stems / IO | `StemMixerSession.cs`, `StemMixdown.cs`, `StereoGuitarSeparation.cs`, `GuidedGuitarSeparation.cs` | Limpeza de temporários em `finally` sem `try/catch` mascara a exceção original — **Corrigido (Etapa 2)** |
| [BUG-13](#bug-13) | Média | RAG / Busca | `MusicalChunkBuilder.cs`, `MusicBm25Index.cs`, `MusicRagRetriever.cs` | Colisão de `ChunkId` em anotações no mesmo minuto causa `ArgumentException` na busca RAG — **Corrigido (Etapa 4)** |
| [BUG-14](#bug-14) | Média | MusicXML | `MusicXmlExporter.cs`, `MusicXmlExporter.Rhythm.cs` | `<pedal>` invertido no mesmo compasso e deslocado com múltiplas vozes na pauta 1 — **Corrigido (Etapa 3)** |
| [BUG-15](#bug-15) | Média | Ritmo | `RhythmAnalyzer.cs`, `RhythmPipeline.cs`, `TempoChangeService.cs` | `MinimumSegmentIntervals` é ignorado em `RhythmAnalyzer` (constante fixa `8`) — **Corrigido (Etapa 3)** |
| [BUG-16](#bug-16) | Média | MusicXML | `MusicXmlExporter.Rhythm.cs` | `WriteSlice` aplica `Notation.Type` da nota inteira em cada fatia ligada — **Corrigido (Etapa 3)** |
| [BUG-17](#bug-17) | Média | UI / WebView2 | `GuitarTutorWindow.PdfPreview.cs`, `GuitarTutorWindow.xaml.cs` | Loop de re-agendamento de `PdfPreview` em erro/vazio e vazamento de `panda-partitura-*` em `%TEMP%` — **Corrigido (Etapa 3)** |
| [BUG-18](#bug-18) | Média | Formatador | `NoteFormatter.cs` | `process.Kill()` desprotegido no `finally` e perda do erro real de `stderr` em `IOException` — **Corrigido (Etapa 1)** |
| [BUG-19](#bug-19) | Média | Pet / UI | `PetWindow.xaml.cs` | `PetImage_LostMouseCapture` e `PetImage_MouseLeftButtonUp` são `async void` sem `try/catch` — **Corrigido (Etapa 1)** |
| [BUG-20](#bug-20) | Média | Temas WPF | `App.xaml`, `ImageEditorTheme.xaml`, `NativeTheme.xaml` | Estilo global implícito de `ListBoxItem` sem `x:Key`, contraste quebrado no hover, caret escuro e seta deslocada — **Corrigido (Etapa 5)** |
| [BUG-21](#bug-21) | Baixa | Mesa / DSP | `StemMixer.cs` | Re-seek e recriação repetida de `WdlResamplingSampleProvider` no EOF de faixas reamostradas — **Corrigido (Etapa 2)** |
| [BUG-22](#bug-22) | Baixa | BANQUET CPU | `separate_guitar_banquet.py` | Variáveis BLAS/OpenMP fixadas em `"2"` antes do parsing de `--threads` — **Corrigido (Etapa 2)** |
| [BUG-23](#bug-23) | Baixa | RAG / Ollama | `MusicEmbeddingClient.cs` | Envio de todos os chunks em um único lote HTTP sujeito ao limite de 8 MiB e timeout único — **Corrigido (Etapa 4)** |
| [BUG-24](#bug-24) | Baixa | Janelas WPF | `WindowPip.cs`, `CubeController.cs`, `ConsoleWindow.Editor3D.cs`, `ClipboardCache*.cs` | Chamadas a `DragMove()` sem `try/catch (InvalidOperationException)` — **Corrigido (Etapa 5)** |
| [BUG-25](#bug-25) | Baixa | Console / Notas | `ConsoleWindow.Editor3D.cs`, `ConsoleWindow.xaml.cs` | Excluir rascunho em `OpenDraftsWindow` carrega-o no editor antes da exclusão — **Corrigido (Etapa 5)** |

---

## 3. Catálogo Detalhado de Bugs e Correções

---

### Subsistema A — Mesa de Som de Stems e Separação de Guitarras/Stems

#### <a id="bug-02"></a>`BUG-02` — Limite rígido de 64 KiB no `stderr` encerra prematuramente Demucs (e workers com descarte de erro) — **[Corrigido na Etapa 1]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/PetAi/PetProcessRunner.cs` (linhas 18, 42, 125–149)
  - `Tools/MusicAudio/separate_stems.py` (linhas 112, 121–122)
- **Causa técnica:** `separate_stems.py` redireciona o `stdout` do Demucs para `sys.stderr` (`contextlib.redirect_stdout(sys.stderr)`) e executa `demucs_main` com progresso/logs ativos (`tqdm`, warnings de PyTorch/torchaudio/Demucs). No lado C#, `PetProcessRunner.RunAsync` drena `StandardError` com teto rígido `MaximumErrorBytes = 64 * 1024` (mesmo quando `includeErrorDetail == false`, caso de `WslWhisperService` e `WslPiperVoice` usando `Stream.Null`) e lança `InvalidDataException` assim que `read > remaining`, acionando `StopForStreamFailure` e matando o processo.
- **Impacto/Sintoma:** Em áudios longos, com `shifts > 1` ou avisos verbosos no WSL, a execução do Demucs (ou de `faster-whisper`/`piper`) falha perto da conclusão com `"excedeu o limite de saída."`.
- **Correção recomendada:**
  1. Em `PetProcessRunner.DrainAsync`, nunca abortar o processo por volume de saída em `stderr`: quando `destination == Stream.Null`, drenar até EOF descartando os bytes; quando capturar erros (`includeErrorDetail == true`), usar um buffer circular / retenção limitada (ex.: últimos 64 KiB para diagnóstico) continuando a drenagem até EOF sem lançar `InvalidDataException`.
  2. Em `separate_stems.py`, reduzir verbosidade de progresso do `demucs_main` quando não houver erro.
- **Teste de regressão sugerido:** Em `Tests/PandaAi.Core/`, testar `PetProcessRunner` executando um subprocesso que escreva > 128 KiB em `stderr` e retorne código `0`, garantindo conclusão bem-sucedida tanto com `includeErrorDetail = false` quanto com `includeErrorDetail = true`.

---

#### <a id="bug-03"></a>`BUG-03` — Cancelamento total de fase (notch de $-\infty\text{ dB}$) na frequência de corte no modo Timbre — **[Corrigido na Etapa 2]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/MusicTutor/StereoGuitarSeparation.cs` (linhas 120–127, 143–151)
- **Causa técnica:** `WriteComponents` filtra o sinal em paralelo com `BiQuadFilter.LowPassFilter` e `BiQuadFilter.HighPassFilter` de 2ª ordem ($Q = 1/\sqrt{2} \approx 0{,}707107$) preservando a mesma polaridade em ambas as bandas. Em biquads RBJ de 2ª ordem, a resposta em $\omega_0$ é $-jQ$ no passa-baixas e $+jQ$ no passa-altas (defasagem exata de $180^\circ$), resultando em $H_{\text{LP}}(j\omega_0) + H_{\text{HP}}(j\omega_0) = 0$.
- **Impacto/Sintoma:** Ao habilitar ou mixar `"Guitarra · corpo"` e `"Guitarra · brilho"` simultaneamente na Mesa de Stems, há um vale profundo (cancelamento total) exatamente na frequência de divisão configurada.
- **Correção recomendada:** Inverter a polaridade da banda passa-altas (`samples[i] = -highFilters[i % channels].Transform(samples[i])`), tornando `LP + (-HP)` um *all-pass* plano em $Q = 1/\sqrt{2}$, ou evoluir para crossover Linkwitz-Riley de 4ª ordem (LR4).
- **Teste de regressão sugerido:** Em `Tests/MusicTutor.Core/`, alimentar uma senoide exatamente na frequência de corte (`cutoff`) através de `StereoGuitarSeparation` em modo Timbre e validar que a soma `corpo + brilho` preserva amplitude unitária (sem queda > 1 dB).

---

#### <a id="bug-09"></a>`BUG-09` — Cache corrompido ou inacessível derruba `SeparateCachedAsync` em vez de regerar — **[Corrigido na Etapa 2]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/WslStemSeparationService.cs` (linhas 185–192, 290–309)
  - `Services/MusicTutor/Rhythm/StageArtifactStore.cs` (linha 35)
- **Causa técnica:** O delegate `validateCached` passado a `StageArtifactStore.GetOrCreateAsync` chama `JsonSerializer.Deserialize<CachedStemsPayload>` sem capturar `JsonException` e acessa `cached.Result.Stems.Count` em `AllStemsIntactAsync` sem validar nulidade de `cached.Result`, `cached.Result.Stems` ou `cached.StemHashes`. O `StageArtifactStore` protege apenas `manifest.json`, não o payload validado pelo callback; além disso, `AllStemsIntactAsync` captura só `FileNotFoundException`/`DirectoryNotFoundException`, deixando propagar `UnauthorizedAccessException`/`IOException`.
- **Impacto/Sintoma:** Qualquer cache parcial, incompatível entre versões ou com permissão bloqueada quebra a separação de stems em vez de tratá-lo como *cache miss*.
- **Correção recomendada:** Envolver `validateCached` e `AllStemsIntactAsync` em `try/catch` para `JsonException`, `IOException` e `UnauthorizedAccessException` retornando `false`, além de validar explicitamente `cached?.Result?.Stems` e `cached.StemHashes` não nulos.
- **Teste de regressão sugerido:** Teste unitário em `MusicTutor.Core` gravando JSON inválido / payload com `Result = null` no diretório de cache e verificando que `GetOrCreateAsync` / validação retorna `false` e dispara nova geração sem exceção.

---

#### <a id="bug-10"></a>`BUG-10` — Amostras `NaN`/`Infinity` em WAVs 32-bit float corrompem saída e burlam detecção de saturação — **[Corrigido na Etapa 2]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/StemMixer.cs` (linhas 208–237, 242–251)
- **Causa técnica:** Em `MixBlock`, as amostras lidas de `_scratch` são somadas em `buffer` e passadas para `Math.Max(masterPeak, Math.Abs(value))` e `Math.Clamp(value, -1, 1)` sem verificar `float.IsFinite`. Em .NET, `Math.Clamp(float.NaN, -1, 1)` devolve `float.NaN`, propagando `NaN` para a saída WASAPI/WaveOut e exportações Float32, enquanto `ReportPeak` (`while (peak > previous)`) ignora `NaN` silenciosamente. (Os módulos irmãos `StemWaveform.cs` L40, `StemMixdown.cs` L105 e `StereoGuitarSeparation.cs` L152/L189 já tratam não finitos.)
- **Impacto/Sintoma:** Um único sample `NaN` em um stem 32-bit float muta ou gera estalos/corrupção na reprodução e exportação sem acionar o indicador de clipping.
- **Correção recomendada:** Sanitizar na leitura de cada stem e na saída master: descartar/zerar amostras com `!float.IsFinite(...)` antes do acúmulo e garantir `buffer[i] = float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f`.
- **Teste de regressão sugerido:** Criar WAV 32-bit float sintético contendo `float.NaN` e `float.PositiveInfinity` em um frame e verificar que `StemMixer.Read` produz apenas amostras finitas em `[-1, 1]` sem `NaN` nos demais canais.

---

#### <a id="bug-11"></a>`BUG-11` — Race condition no EOF de `BufferedStemPlayback` gera falso *underrun* e bloco extra de silêncio — **[Corrigido na Etapa 2]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/BufferedStemPlayback.cs` (linhas 49–64, 93, 104)
- **Causa técnica:** Em `Read`, `_finished` é lido na linha 50 antes de `Volatile.Read(ref _written)` na linha 51. Se a thread produtora gravar o último bloco, publicar `_written` (L93) e definir `_finished = true` (L104) entre L50 e L51, o consumidor vê `finished == false` (stale) com `available < count`, preenchendo o restante do buffer com zeros, incrementando `_underruns`/`_missing` e retornando `count` em vez de `available`.
- **Impacto/Sintoma:** O painel de diagnóstico exibe falsas `"Faltas no buffer"` ao final da faixa e injeta até um buffer inteiro de silêncio extra antes de `PlaybackStopped`.
- **Correção recomendada:** Quando `available < count && !finished`, reler `_finished` (com `Volatile.Read` ou `volatile`) e `Volatile.Read(ref _written)`; se `_finished` já for `true` e não houver mais samples novos, retornar `available` sem preencher zeros nem incrementar contadores de *underrun*.
- **Teste de regressão sugerido:** Teste de estresse concorrente produtor/consumidor em `MusicTutor.Core` executando dezenas de ciclos curtos de `BufferedStemPlayback` até EOF e asserindo `Underruns == 0` quando o produtor conclui normalmente.

---

#### <a id="bug-12"></a>`BUG-12` — Remoção de temporários em `finally` sem `try/catch` pode mascarar a exceção original — **[Corrigido na Etapa 2]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/StemMixerSession.cs` (linhas 99–102)
  - `Services/MusicTutor/StemMixdown.cs` (linhas 52–55)
  - `Services/MusicTutor/StereoGuitarSeparation.cs` (linhas 108–111)
  - `Services/MusicTutor/GuidedGuitarSeparation.cs` (linhas 132–135)
- **Causa técnica:** Os blocos `finally` invocam `File.Delete(temporary)` ou `Directory.Delete(staging, recursive: true)` diretamente, sem capturar `IOException` ou `UnauthorizedAccessException` (diferentemente de `WslStemSeparationService.DeleteUnpublishedFolder`, L265–273).
- **Impacto/Sintoma:** Durante cancelamento (`OperationCanceledException`) ou erro no processamento, caso antivírus/indexador ou processo WSL recém-encerrado mantenha handle temporário aberto, a exceção de limpeza no `finally` substitui e oculta o erro original.
- **Correção recomendada:** Extrair helper compartilhado `TryDeleteFileQuietly` / `TryDeleteDirectoryQuietly` (capturando `IOException` e `UnauthorizedAccessException`) e reutilizá-lo nos 4 blocos `finally`.
- **Teste de regressão sugerido:** Teste mantendo um handle exclusivo aberto sobre o arquivo temporário enquanto o callback interno lança `OperationCanceledException`, verificando que a exceção preservada é `OperationCanceledException` e não `IOException`.

---

#### <a id="bug-21"></a>`BUG-21` — Re-seek e recriação repetida de `WdlResamplingSampleProvider` no EOF de faixas reamostradas — **[Corrigido na Etapa 2]**
- **Severidade:** Baixa
- **Arquivos e linhas:**
  - `Services/MusicTutor/StemMixer.cs` (linhas 296, 303–317)
- **Causa técnica:** `SetMixRate` calcula `Frames = (long)Math.Ceiling((double)SourceFrames * mixRate / SampleRate)`. Quando `SampleRate != _mixRate`, `WdlResamplingSampleProvider.Read` pode atingir EOF retornando `read < frames` (ou `0`) antes de `outputFrame` atingir `Frames`. Como `_nextFrame = outputFrame + read`, nos blocos finais até `TrimEnd` a condição `_nextFrame != outputFrame` volta a ficar verdadeira a cada bloco, executando seek no `_reader` e recriando `WdlResamplingSampleProvider` repetidamente.
- **Impacto/Sintoma:** Alocações e seeks desnecessários próximos ao fim de faixas com sample rate diferente da mesa, gerando jitter no loop de buffer.
- **Correção recomendada:** Ao obter `read == 0` do resampler (ou marcar `_eofReached` até um próximo seek real fora de sequência), avançar `_nextFrame = outputFrame + frames` em vez de disparar novo seek/reconstrução a cada chamada.
- **Teste de regressão sugerido:** Mixar faixa 44.1 kHz em mesa configurada a 48 kHz até além do último frame e verificar ausência de exceções/alocações extras no término.

---

#### <a id="bug-22"></a>`BUG-22` — Threads BLAS/OpenMP fixadas em `"2"` antes do parsing de `--threads` no BANQUET — **[Corrigido na Etapa 2]**
- **Severidade:** Baixa
- **Arquivos e linhas:**
  - `Tools/MusicAudio/separate_guitar_banquet.py` (linhas 12–13, 16, 34, 126)
- **Causa técnica:** `OPENBLAS_NUM_THREADS`, `OMP_NUM_THREADS` e `MKL_NUM_THREADS` são definidas como `"2"` no topo do módulo (L12–13) antes do `import numpy` (L16) e antes do `argparse` ler `--threads` (L126). Apenas `torch.set_num_threads(threads)` (L34) recebe o argumento do usuário.
- **Impacto/Sintoma:** Configurar `1` thread (para poupar CPU) ou `4..8` threads (para acelerar separação) não ajusta os pools BLAS/OpenMP já inicializados pelo `numpy`.
- **Correção recomendada:** Fazer o parsing dos argumentos CLI antes de exportar as variáveis de ambiente de threads e antes de importar `numpy`/`torch`.
- **Teste de regressão sugerido:** Inspeção unitária ou teste CLI com `--threads 4` verificando `os.environ["OMP_NUM_THREADS"] == "4"` antes da inicialização do `numpy`/`torch`.

---

### Subsistema B — IA Musical, Partitura (MusicXML/PDF), Ritmo e Base de Conhecimento (RAG/LLM)

#### <a id="bug-04"></a>`BUG-04` — `highpass_cutoff_hz` enviado via `--config-json` é completamente ignorado em `analyze_music.py` — **[Corrigido na Etapa 3]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Tools/MusicAudio/analyze_music.py` (linhas 152, 850–851, 976, 1322)
- **Causa técnica:** Em Python, valores default de parâmetros são avaliados uma única vez na definição da função. `def highpass_filter(mono: Any, sr: int, cutoff_hz: float = FREQUENCIA_CORTE_PASSA_ALTAS_HZ)` (L976) captura `55.0` no carregamento do módulo. Posteriormente, `main()` chama `aplicar_configuracao_json(args.config_json)` (L1295), atualizando o global `FREQUENCIA_CORTE_PASSA_ALTAS_HZ` (L851), mas `highpass_filter(mono, sr)` (L1322) é chamado sem argumento explícito, aplicando sempre `55.0 Hz`.
- **Impacto/Sintoma:** Presets e ajustes de passa-altas (ex.: baixo em `25 Hz` ou guitarra rock em `75 Hz`) configurados na UI não produzem qualquer efeito antes de SwiftF0/PESTO.
- **Correção recomendada:** Alterar a assinatura para `cutoff_hz: float | None = None` e resolver `if cutoff_hz is None: cutoff_hz = FREQUENCIA_CORTE_PASSA_ALTAS_HZ` no corpo da função (ou passar `FREQUENCIA_CORTE_PASSA_ALTAS_HZ` explicitamente em L1322). Verificar padrão semelhante em outras funções configuráveis por `--config-json` no mesmo arquivo.
- **Teste de regressão sugerido:** Teste Python chamando `aplicar_configuracao_json` com `highpass_cutoff_hz = 200.0` e validando que `highpass_filter` atenua uma senoide de `80 Hz` conforme o novo corte.

---

#### <a id="bug-05"></a>`BUG-05` — Race conditions de escrita e `.tmp` determinístico em `MusicKnowledgeStore` (exposto via `MusicKnowledgeBaseWindow`) — **[Corrigido na Etapa 4]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/MusicTutor/Knowledge/MusicKnowledgeStore.cs` (linhas 119–288, 397–420 — `WriteAtomic`, `UpsertCatalog`, `RebuildAndPersistSong`, `SaveEmbeddings`, `RecordRunAndReindexAsync`, `RegisterStemLinksAsync`)
  - `Windows/MusicKnowledgeBaseWindow.xaml.cs` (linhas 213–234 — `IndexEmbeddings_Click`)
- **Causa técnica:**
  1. `MusicKnowledgeStore` não possui sincronização (`SemaphoreSlim` nem lock de arquivo), `WriteAtomic` usa caminho temporário determinístico `destinationPath + ".tmp"` (L417) e `UpsertCatalog` executa ciclo *read-modify-write* desprotegido (L397–403).
  2. Em `MusicKnowledgeBaseWindow.IndexEmbeddings_Click` (L213–234), o handler `async void` desabilita apenas `IndexEmbeddingsButton`, mantendo ativos `AddSongNoteButton`, `DeleteSongButton`, `DeleteSelectedRunButton`, `ReindexChunksButton`, importação de pacote e o próprio fechamento da janela durante o `await` de rede ao Ollama, sem `CancellationToken` nem verificação de janela fechada.
- **Impacto/Sintoma:** `IOException` por colisão no `.tmp` compartilhado, *lost updates* em `catalog.json`/`song.json` (perda silenciosa de anotações, análises ou músicas) e atualização de controles após o modal já ter sido fechado.
- **Correção recomendada:**
  1. Serializar operações de escrita/leitura-modificação em `MusicKnowledgeStore` (ex.: `SemaphoreSlim` por store + lock de arquivo interprocesso no padrão de `StageArtifactStore.AcquireAsync`) e usar arquivo temporário único `$"{destinationPath}.{Guid.NewGuid():N}.tmp"`.
  2. Em `MusicKnowledgeBaseWindow`, gerenciar um `CancellationTokenSource` cancelado em `OnClosed`, bloquear mutações concorrentes durante indexação e evitar tocar controles após o fechamento.
- **Teste de regressão sugerido:** Teste concorrente em `MusicTutor.Core` disparando `Task.WhenAll` com múltiplas chamadas simultâneas de `RecordRunAndReindexAsync` + `AddAnnotationAsync` + `SaveEmbeddings` sobre o mesmo `MusicKnowledgeStore` e validando integridade final de `catalog.json` e `song.json`.

---

#### <a id="bug-06"></a>`BUG-06` — `FixedPulsesPerBar` diferente de `3`, `4` ou `6` descarta o mapa de andamento em `ScoreTimeline` (e `6` triplica o BPM) — **[Corrigido na Etapa 3]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/MusicTutor/Rhythm/RhythmAnalyzer.cs` (linhas 32–38, 159–169 — `InferMeter` e `PulseAt`)
  - `Services/MusicTutor/Rhythm/ScoreTimeline.cs` (linhas 25–34)
- **Causa técnica:** `InferMeter` aceita `fixedPulsesPerBar` entre `2` e `12` (`RhythmWorkerParameters.cs:61`), gerando compassos como `2/4`, `5/4`, `7/4`, etc., ou `6/8` para `6`. Porém, `DescribeTempo -> PulseAt` (L163–168) mapeia apenas `6 => (3, 8)` e `3 or 4 => (1, 4)`, retornando `(null, null)` para `2, 5, 7, 8..12`. Em `ScoreTimeline` (L27), qualquer `TempoSegment` com `PulseNumerator == null` é descartado, revertendo para `DefaultTempo = 120 BPM`. Além disso, quando `fixedPulsesPerBar == 6`, há 6 pulsos por compasso `6/8` (cada pulso = colcheia `1/8`), mas `PulseAt` aplica `(3, 8)` (semínima pontuada), multiplicando o BPM efetivo por `3`.
- **Impacto/Sintoma:** Análises com compasso fixo `2/4`, `5/4`, `7/4` têm o andamento real descartado e exportam MusicXML/PDF a `120 BPM`; análises com `FixedPulsesPerBar = 6` exportam andamento `3x` mais rápido.
- **Correção recomendada:** Propagar explicitamente na seção métrica se o compasso composto (`6/8`) está em pulso binário ternário `(3, 8)` (2 batidas/compasso) ou em 6 subdivisões `(1, 8)`, e mapear qualquer compasso simples com denominador `4` (`2/4, 3/4, 4/4, 5/4, 7/4...`) para `(1, 4)`.
- **Teste de regressão sugerido:** Testes em `MusicRhythm.Core` validando `ScoreTimeline` e BPM exportado para `FixedPulsesPerBar = 2`, `5`, `6` e `7` a partir de faixa sintética a `90 BPM`.

---

#### <a id="bug-07"></a>`BUG-07` — Acidentes ocorrentes em `SheetMusicPdfExporter` vazam entre oitavas diferentes no mesmo compasso — **[Corrigido na Etapa 3]**
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/MusicTutor/SheetMusicPdfExporter.cs` (linhas 466, 521–529, 638–645)
- **Causa técnica:** `measureAccidentals` é inicializado a partir de `BuildKeyAccidentalMap(measure.Fifths)` indexado apenas por `diatonicInOctave` (`0..6`) e sofre mutação in-place em `DrawChordOrNote` (L644: `measureAccidentals[diatonicInOctave] = alter`). Um acidente ocorrente em uma oitava sobrescreve o estado de todas as demais oitavas da mesma classe de altura no compasso.
- **Impacto/Sintoma:** Viola a regra padrão de notação musical: em Dó Maior, `F#4` seguido de `F#5` omite o `#` em `F#5`, enquanto `F#4` seguido de `F5` desenha um bequadro espúrio em `F5`.
- **Correção recomendada:** Preservar o dicionário da armadura (`0..6`) como base imutável de fallback por compasso e armazenar acidentes ocorrentes em um mapa separado indexado por posição diatônica absoluta `absDiatonic = octave * 7 + diatonicInOctave`.
- **Teste de regressão sugerido:** Teste em `MusicTutor.Core` inspecionando o stream PDF/modelo de acidentes desenhados para um compasso contendo `F#4` + `F#5` + `F4` em Dó Maior (deve desenhar `#` em `F#4`, `#` em `F#5` e bequadro apenas em `F4`).

---

#### <a id="bug-13"></a>`BUG-13` — Colisão de `ChunkId` em `MusicalChunkBuilder` provoca `ArgumentException` na busca RAG — **[Corrigido na Etapa 4]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/Knowledge/MusicalChunkBuilder.cs` (linhas 85–94, 380–381)
  - `Services/MusicTutor/Knowledge/MusicBm25Index.cs` (linha 49)
  - `Services/MusicTutor/Knowledge/MusicRagRetriever.cs` (linha 109)
- **Causa técnica:** `CreateChunk` calcula `ChunkId` a partir de `songId|kind|runId|sectionLabel|measureStart|measureEnd|startSeconds|text`, sem incluir `note.NoteId` (ou índice do item). Para `UserAnnotation`, o cabeçalho formata a data apenas até o minuto (`dd/MM HH:mm`, L90). Duas anotações iguais criadas no mesmo minuto geram o mesmo `ChunkId`. Na consulta, `MusicBm25Index.ScoreDocuments` (`ToDictionary(d => d.Id, ...)`) e `MusicRagRetriever.Search` (`ToDictionary(c => c.ChunkId, ...)`) lançam `ArgumentException` por chave duplicada.
- **Impacto/Sintoma:** Toda consulta RAG / simulação que inclua a música ou busque no catálogo inteiro falha com exceção não tratada de chave duplicada.
- **Correção recomendada:** Incluir `note.NoteId` (ou identificador/índice único de origem) na semente do hash em `CreateChunk`, além de usar deduplicação defensiva / `GroupBy(c => c.ChunkId)` ao montar os dicionários no BM25 e no `MusicRagRetriever`.
- **Teste de regressão sugerido:** Adicionar duas `SongNote` idênticas no mesmo minuto em `MusicTutor.Core`, gerar chunks e executar `MusicRagRetriever.Search` validando zero exceções e `ChunkId`s distintos.

---

#### <a id="bug-14"></a>`BUG-14` — Eventos de pedal (`<pedal>`) no MusicXML em ordem invertida no mesmo compasso e deslocados com múltiplas vozes na pauta 1 — **[Corrigido na Etapa 3]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/MusicXmlExporter.cs` (linhas 352–375 — `InsertPedalEvent`)
  - `Services/MusicTutor/MusicXmlExporter.Rhythm.cs` (linhas 166–186 — `AppendRhythmPedals`)
- **Causa técnica:**
  1. `InsertPedalEvent` (L366–370) insere cada `<direction>` imediatamente após `<attributes>`/`<print>` via `anchor.AddAfterSelf(...)` (ou `AddFirst`). Quando `start` e `stop` caem no mesmo compasso, a inserção sucessiva coloca `stop` **antes** de `start` no XML, invalidando o *spanner* `<pedal line="yes"/>` em editores como MuseScore.
  2. `AppendRhythmPedals` (L172–174) calcula `durations[i]` somando todas as notas não-acorde com `staff is null or 1`. Havendo 2+ vozes na pauta 1 (separadas por `<backup>`), a duração medida fica multiplicada pelo número de vozes, empurrando os pedais seguintes para compassos incorretos.
- **Impacto/Sintoma:** Pedais quebrados/invertidos ao abrir o MusicXML no MuseScore e dessincronizados em partituras polifônicas na pauta superior.
- **Correção recomendada:** Calcular a duração de cada compasso considerando apenas uma voz da pauta 1 (ex.: menor `voice`) ou consultando o `ScoreTimeline`, e inserir direções de pedal na posição temporal correta (preservando `start` antes de `stop`).
- **Teste de regressão sugerido:** Teste em `MusicTutor.Core` exportando compasso com 2 vozes na pauta 1 e pedal iniciando e terminando no mesmo compasso, verificando ordem XML (`start` seguido de `stop`) e `measureIndex` exato do pedal subsequente.

---

#### <a id="bug-15"></a>`BUG-15` — `TempoSegmentParameters.MinimumSegmentIntervals` é ignorado em `RhythmAnalyzer` (constante fixa `8`) — **[Corrigido na Etapa 3]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/Rhythm/RhythmAnalyzer.cs` (linhas 87, 180–196)
  - `Services/MusicTutor/Rhythm/RhythmPipeline.cs` (linha 49)
  - `Services/MusicTutor/Rhythm/TempoChangeService.cs` (linha 22)
- **Causa técnica:** `TempoChangeService.ProposeAsync` envia `parameters.MinimumSegmentIntervals` (padrão `4`, faixa `2..64`, também `4` no preset "Piano Clássico Expressivo (Rubato)") para o script Ruptures (`segment_tempo.py`). Entretanto, `RhythmPipeline` não repassa esse parâmetro para `RhythmAnalyzer.Analyze`, e `AddSegments` usa `const int minimumIntervals = MinimumTrendIntervals;` (`8`, L182).
- **Impacto/Sintoma:** Mudanças de andamento detectadas entre 2 e 7 batidas (inclusive o padrão `4` e o preset Rubato) são silenciosamente descartadas na montagem dos `TempoSegment`s.
- **Correção recomendada:** Encaminhar `MinimumSegmentIntervals` até `RhythmAnalyzer.Analyze` / `AddSegments` (preservando piso mínimo seguro na regressão linear em `Fit` quando menor que 3).
- **Teste de regressão sugerido:** Teste em `MusicRhythm.Core` com segmento de andamento de 4 batidas e `MinimumSegmentIntervals = 4`, garantindo preservação do segmento distinto no resultado.

---

#### <a id="bug-16"></a>`BUG-16` — `WriteSlice` gera `<type>` incompatível com `<duration>` quando uma nota com `Notation.Type` explícito é fatiada — **[Corrigido na Etapa 3]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/MusicTutor/MusicXmlExporter.Rhythm.cs` (linhas 305–338 — `WriteSlice`)
- **Causa técnica:** `element.Element("type")!.Value = active.Notation?.Type ?? type;` (L316 e L326) e a supressão de `<dot/>` aplicam o `Notation.Type` da nota original completa em **cada fatia** quando a nota é dividida por barra de compasso ou sobreposição polifônica (com `tie`).
- **Impacto/Sintoma:** O MusicXML e o PDF gerado (`SheetMusicPdfExporter.ReadRhythmMeasures`) passam a exibir figuras visuais maiores que o `<duration>` real da fatia (ex.: duas semínimas ligadas ocupando apenas o tempo de duas colcheias).
- **Correção recomendada:** Usar `active.Notation?.Type` apenas quando a fatia representa a nota integral não dividida (`start == active.Start && start + length == active.End`); caso contrário, usar `type` e `dotted` derivados do `length` real da fatia.
- **Teste de regressão sugerido:** Teste em `MusicTutor.Core` fatiando uma nota com `Notation.Type = "quarter"` atravessando barra de compasso em duas colcheias ligadas e verificando `<type>eighth</type>` em ambas as fatias.

---

#### <a id="bug-17"></a>`BUG-17` — Re-agendamento contínuo de `PdfPreview` em estado de erro/vazio e vazamento de pastas `panda-partitura-*` em `%TEMP%` — **[Corrigido na Etapa 3]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Windows/GuitarTutorWindow.PdfPreview.cs` (linhas 48–54, 69–72, 141–148)
  - `Windows/GuitarTutorWindow.xaml.cs` (linha 256)
- **Causa técnica:**
  1. Quando `CreatePdfRender` retorna `null` ou falha em `RefreshPdfPreview`, `_pdfPreviewReady` permanece `false`. Como `UpdateButtons()` (`GuitarTutorWindow.xaml.cs:256`) verifica `if (idle && _lastAnalysis?.Transcription is not null && !_pdfPreviewReady) SchedulePdfPreview();`, qualquer interação subsequente na janela que chame `UpdateButtons()` re-agenda continuamente a geração da prévia mesmo sem mudança de parâmetros.
  2. Em `CleanupPdfPreviews()`, `Directory.Delete(_pdfPreviewFolder, recursive: true)` é chamado logo após `_pdfPreviewWebView?.Dispose()`, enquanto o processo Chromium ainda libera handles de arquivos de forma assíncrona (ou há `File.WriteAllBytesAsync` em curso). A `IOException` é engolida, acumulando pastas `panda-partitura-*` em `%TEMP%`.
- **Impacto/Sintoma:** Re-execução repetitiva de erros/validações de prévia na UI e acúmulo contínuo de diretórios temporários com PDFs órfãos em `%TEMP%`.
- **Correção recomendada:** Marcar `_pdfPreviewReady = true` ao atingir estado terminal para a revisão atual (vazio ou erro, resetando em `SchedulePdfPreview` ao alterar inputs) e varrer diretórios `panda-partitura-*` órfãos no startup/fechamento (ou fazer retry breve após `Dispose()`).
- **Teste de regressão sugerido:** Verificar em teste de ciclo de estado da janela/helper que erro de geração de PDF não reagenda `SchedulePdfPreview()` em chamadas repetidas de `UpdateButtons()` sem alteração de campos.

---

#### <a id="bug-23"></a>`BUG-23` — `MusicEmbeddingClient.IndexSongEmbeddingsAsync` envia todos os chunks em um único lote HTTP sem particionamento — **[Corrigido na Etapa 4]**
- **Severidade:** Baixa
- **Arquivos e linhas:**
  - `Services/MusicTutor/Knowledge/MusicEmbeddingClient.cs` (linhas 15, 137–158)
- **Causa técnica:** `IndexSongEmbeddingsAsync` envia `chunks.Select(c => c.Text).ToArray()` em uma única chamada `POST /api/embed`, sujeita ao limite fixo `MaximumResponseBytes = 8 * 1024 * 1024` (8 MiB) e a um único `configuration.Timeout`. Músicas longas (~140+ chunks) com embeddings de alta dimensionalidade (2048–4096 floats em JSON) ultrapassam 8 MiB ou o timeout único.
- **Impacto/Sintoma:** Falha com `InvalidDataException` ou timeout ao vetorizar músicas extensas.
- **Correção recomendada:** Particionar `chunks` em sub-lotes (ex.: 16–32 chunks por chamada `/api/embed`), reportando progresso incremental e validando consistência de dimensão entre todos os lotes.
- **Teste de regressão sugerido:** Teste com mock HTTP em `MusicTutor.Core` enviando 70 chunks e verificando múltiplas requisições em lotes menores agregadas em ordem correta.

---

### Subsistema C — Infraestrutura WPF, Rede, Ferramentas e Temas

#### <a id="bug-01"></a>`BUG-01` — `PetWindow.CloseApplication()` chama `Application.Shutdown()` sem disparar `Closing` de `WorkflowsWindow` e `ConsoleWindow` — **[Corrigido na Etapa 1]**
- **Severidade:** Crítica
- **Arquivos e linhas:**
  - `Windows/PetWindow.xaml.cs` (linhas 777–811)
  - `Windows/WorkflowsWindow.xaml.cs` (linhas 29–30, 232–255)
  - `Windows/ConsoleWindow.xaml.cs` (linhas 101, 427)
- **Causa técnica:** `PetWindow.CloseApplication()` fecha coordenadamente apenas `TaskNoteWindow`, `GuitarTutorWindow` e `PetVoiceWindow`, e em seguida chama `application.Shutdown()`. No WPF, `Application.Shutdown()` **não dispara `Window.Closing`** nas demais janelas abertas (dispara apenas `Closed` e `App.OnExit`). Em `WorkflowsWindow`, toda a restauração do sistema (`_capture.Dispose()`, que libera `SystemProxyLease` e remove `TemporaryRootTrust`) e `_packets.StopAsync()` (`pktmon`) está em `Window_Closing` (L232–255), enquanto `Closed` (L30) apenas para `_timer` e `_networkTimer`. O mesmo ocorre com `ConsoleWindow.OnClosing` (`ConfirmDiscard()`), que é ignorado.
- **Impacto/Sintoma:** Ao clicar em `"Fechar Aplicação"` no menu do Pet com a `WorkflowsWindow` capturando tráfego:
  1. O proxy do Windows (`SystemProxyLease`) permanece preso em `127.0.0.1:<porta>` sem servidor ouvindo, derrubando acesso à internet da máquina;
  2. O certificado CA raiz temporário (`TemporaryRootTrust`) permanece instalado no store do usuário;
  3. A captura `pktmon` segue ativa em segundo plano;
  4. Alterações não salvas em `ConsoleWindow` são perdidas sem diálogo de confirmação.
- **Correção recomendada:** Expor `RequestCloseAsync()` em `WorkflowsWindow` e `ConsoleWindow` (ou padronizar interface comum de fechamento coordenado) e incluí-las no loop de `PetWindow.CloseApplication()` antes de chamar `application.Shutdown()`. Como rede de segurança adicional, garantir liberação idempotente do proxy/certificado/captura em `App.OnExit` caso o processo encerre de forma não coordenada.
- **Teste de regressão sugerido:** Teste de integração/UI verificando que, ao acionar `CloseApplication()` com `WorkflowsWindow` e `ConsoleWindow` abertas, `Window_Closing` / `RequestCloseAsync` é executado em ambas e `SystemProxyLease` + `pktmon` são devidamente encerrados.

---

#### <a id="bug-08"></a>`BUG-08` — `NativeApiService.SendWithRedirectsAsync` reenvia `StreamContent` já consumido em redirects 307/308 — **[Já coberto / Falso positivo em .NET 10]**
- **Verificação:** No .NET 10 (`StreamContent` sobre `FileStream` com `CanSeek == true`), o `HttpClient` rebobina o stream automaticamente ao reenviar o conteúdo após `307`/`308`. Esse cenário já é validado para uploads `"Binário"` e `"Multipart"` em `Tests/HttpFlow.Core/Program.cs:436-441` (`"upload preserves file hash after 307"`).
- **Severidade:** Alta
- **Arquivos e linhas:**
  - `Services/NativeApiService.cs` (linhas 118–139, 215, 238–255)
- **Causa técnica:** Para payloads `"Binário"` e `"Multipart"` com arquivo, `OpenUpload()` encapsula um `FileStream` em `StreamContent`. Em `SendWithRedirectsAsync`, redirecionamentos que preservam método e corpo (HTTP 307/308) atribuem o mesmo `content = original.Content` a `next.Content` e invocam `_client.SendAsync(next, ...)`. Como o stream já foi lido no primeiro envio, o `HttpClient` lança `InvalidOperationException` (*"The stream was already consumed. It cannot be read again."*).
- **Impacto/Sintoma:** Qualquer upload de arquivo (`Binário` ou `Multipart`) com `"Seguir redirecionamentos"` habilitado que receba HTTP 307/308 falha com erro de transporte.
- **Correção recomendada:** Receber um factory `Func<HttpContent?>` (que recria o `HttpContent`/reabre o `FileStream` ou rebobina streams *seekable*) ao seguir redirects que preservam corpo, ou interromper o redirect informando via `RedirectNotice` quando o corpo não puder ser reenviado.
- **Teste de regressão sugerido:** Teste unitário usando `HttpMessageHandler` simulado retornando `307 Temporary Redirect` para um payload de upload e validando que a segunda requisição recebe o corpo completo com sucesso (status 200).

---

#### <a id="bug-18"></a>`BUG-18` — `NoteFormatter.FormatAsync` tem `process.Kill()` desprotegido no `finally` e perde erro real do `stderr` em encerramento prematuro do `node` — **[Corrigido na Etapa 1]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Services/NoteFormatter.cs` (linhas 52–66)
- **Causa técnica:**
  1. Na linha 66, `finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }` não captura `InvalidOperationException`/`Win32Exception` caso o processo termine entre `HasExited` e `Kill`, podendo mascarar `TimeoutException` ou `OperationCanceledException`.
  2. Nas linhas 54–58, se o `node` encerrar imediatamente com erro antes de consumir o `stdin`, `await process.StandardInput.WriteAsync(...)` lança `IOException` (*pipe ended*) antes de aguardar `output`, `errors` (`StandardError`) e `WaitForExitAsync`, perdendo a mensagem real do Prettier.
- **Impacto/Sintoma:** Falhas do Node/Prettier exibem `IOException` genérica em vez do diagnóstico real de sintaxe/ambiente, e cancelamentos podem ser mascarados por erro no `finally`.
- **Correção recomendada:** Proteger `Kill()` no `finally` (`try/catch` para `InvalidOperationException`/`Win32Exception`) e capturar `IOException` na escrita do `stdin` para ainda ler `StandardError` e `WaitForExitAsync` (ou reutilizar `PetProcessRunner`, que já implementa esse fluxo).
- **Teste de regressão sugerido:** Teste em `PandaAi.Core` ou `TaskNotes` simulando script que encerra imediatamente escrevendo mensagem em `stderr` sem ler `stdin`, validando preservação da mensagem de `stderr`.

---

#### <a id="bug-19"></a>`BUG-19` — `PetWindow.PetImage_LostMouseCapture` e `PetImage_MouseLeftButtonUp` são `async void` sem `try/catch` — **[Corrigido na Etapa 1]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `Windows/PetWindow.xaml.cs` (linhas 569–581, 583–613)
- **Causa técnica:** Ambos os event handlers são `async void` sem bloco `try/catch` protegendo `voice.Show()`, `voice.Close()` e `await voice.FinishRecordingAsync(...)`. Caso `voice` seja fechado entre o início do pressionamento (*belly hold*) e o `MouseLeftButtonUp`/`LostMouseCapture`, `voice.Show()` lança `InvalidOperationException` diretamente no Dispatcher, derrubando o processo.
- **Impacto/Sintoma:** Crash abrupto do aplicativo inteiro em condições de corrida durante gravação por pressão na barriga do Pet.
- **Correção recomendada:** Envolver o corpo de ambos os handlers em `try/catch` seguro e verificar se `PetVoiceWindow` não foi fechada/disposta antes de chamar `Show()`/`Activate()`/`Close()`.
- **Teste de regressão sugerido:** Garantir via revisão e teste de estado que fechar a janela de voz no meio do hold não propaga exceção no `MouseLeftButtonUp`/`LostMouseCapture`.

---

#### <a id="bug-20"></a>`BUG-20` — Vazamento global de estilo implícito de `ListBoxItem` e defeitos visuais em `ImageEditorTheme.xaml` (e estilo de `Window` ineficaz em `NativeTheme.xaml`) — **[Corrigido na Etapa 5]**
- **Severidade:** Média
- **Arquivos e linhas:**
  - `App.xaml` (linha 10)
  - `Resources/ImageEditorTheme.xaml` (linhas 123–127, 191–216, 236–258, 284, 293–297)
  - `Resources/NativeTheme.xaml` (linha 2)
- **Causa técnica:**
  1. `ImageEditorTheme.xaml` é carregado globalmente em `App.xaml`, mas a linha 236 define `<Style TargetType="ListBoxItem">` **sem `x:Key`**, sobrescrevendo todos os `ListBoxItem` do aplicativo com seleção roxa `#6E3BAF` e `CornerRadius="8"`.
  2. `EditorPrimaryButtonStyle` (L123–127) usa `Foreground="#241833"` sobre `#D0A7FF`, mas herda o `ControlTemplate` de `EditorButtonStyle` cujo trigger `IsMouseOver` (L109) troca o fundo para azul escuro `#2E3556` sem alterar `Foreground`, deixando texto escuro sobre fundo escuro no hover.
  3. `EditorTextBoxStyle` (L191–216) não define `CaretBrush`, deixando o cursor de texto preto sobre fundo escuro `#0D1327`.
  4. `EditorExpanderStyle` (L284, L293–297) aplica `<RotateTransform Angle="180"/>` em `ArrowGlyph` sem `RenderTransformOrigin="0.5,0.5"`, deslocando a seta ao girar em torno da origem `(0,0)`.
  5. Em `NativeTheme.xaml` linha 2, `<Style TargetType="Window">` sem `x:Key` não se aplica no WPF a subclasses (`ApiWindow`, `ConsoleWindow`, `WorkflowsWindow`, etc.), apenas à classe base `Window`.
- **Impacto/Sintoma:** Contaminação de estilo em todos os `ListBox` fora do editor de imagem, botão primário ilegível ao passar o mouse, cursor invisível em TextBoxes escuros e seta de `Expander` desalinhada ao expandir.
- **Correção recomendada:** Adicionar `x:Key` ao estilo de `ListBoxItem` (ou restringir o merge de `ImageEditorTheme.xaml` às janelas do editor), ajustar `Foreground` no hover de `EditorPrimaryButtonStyle`, definir `CaretBrush="White"` em `EditorTextBoxStyle`, adicionar `RenderTransformOrigin="0.5,0.5"` em `ArrowGlyph`, e atribuir `x:Key` + aplicação explícita (ou `BasedOn`) para o estilo de janela em `NativeTheme.xaml`.
- **Teste de regressão sugerido:** Inspeção visual das janelas do editor de imagem e de outros `ListBox` (ex.: `MusicKnowledgeBaseWindow`, `GuitarTutorWindow`, `ConsoleWindow`) em execução após ajustes de XAML.

---

#### <a id="bug-24"></a>`BUG-24` — Chamadas a `DragMove()` sem `try/catch (InvalidOperationException)` em múltiplos hosts/janelas — **[Corrigido na Etapa 5]**
- **Severidade:** Baixa
- **Arquivos e linhas:**
  - `Services/WindowPip.cs` (linhas 93–97)
  - `Services/CubeController.cs` (linhas 478–483)
  - `Windows/ConsoleWindow.Editor3D.cs` (linha 44)
  - `Windows/Ferramentas/ClipboardCacheWindow.xaml.cs` (linhas 82–86)
  - `Windows/Ferramentas/ClipboardCacheModalWindow.xaml.cs` (linhas 177–181)
- **Causa técnica:** Diferente de `PetWindow.DragPet()` (L456–463), esses handlers invocam `DragMove()` diretamente em `MouseLeftButtonDown` sem proteger `InvalidOperationException`. Se o botão esquerdo for solto antes de o WPF processar a mensagem (clique rápido, perda de foco ou toque), `Window.DragMove()` lança `InvalidOperationException`.
- **Impacto/Sintoma:** Crash intermitente por exceção não tratada no Dispatcher durante cliques rápidos em janelas PiP, cubos 3D, editor ou modais de Clipboard.
- **Correção recomendada:** Criar helper reutilizável `TryDragMove(Window)` envolvendo `window.DragMove()` em `try/catch (InvalidOperationException)` e utilizá-lo nos 5 locais.
- **Teste de regressão sugerido:** Compilação e validação manual com cliques rápidos repetidos nas áreas arrastáveis dessas janelas.

---

#### <a id="bug-25"></a>`BUG-25` — Excluir rascunho em `ConsoleWindow.OpenDraftsWindow` carrega-o no editor antes da exclusão — **[Corrigido na Etapa 5]**
- **Severidade:** Baixa
- **Arquivos e linhas:**
  - `Windows/ConsoleWindow.Editor3D.cs` (linhas 396–402)
  - `Windows/ConsoleWindow.xaml.cs` (linhas 162–189)
- **Causa técnica:** O clique em `"Excluir selecionado"` atribui `DraftsList.SelectedItem = list.SelectedItem` antes de invocar `DeleteDraft_Click(...)`. A atribuição dispara `Draft_Selected`, que solicita confirmação de descarte do documento aberto no editor e carrega o conteúdo do rascunho prestes a ser excluído.
- **Impacto/Sintoma:** Tentar apagar um rascunho antigo no modal de rascunhos sobrescreve a nota atualmente aberta no editor ou exibe prompt indevido.
- **Correção recomendada:** Extrair método `DeleteDraft(NoteDraft draft)` e invocá-lo diretamente com `(NoteDraft)list.SelectedItem`, sem alterar `DraftsList.SelectedItem`.
- **Teste de regressão sugerido:** Abrir rascunho A no editor, abrir modal de rascunhos, excluir rascunho B e confirmar que o conteúdo de A permanece intacto no editor sem prompt de descarte.

---

## 4. Plano de Correção em Etapas (Roadmap)

Recomenda-se executar as correções em **5 etapas incrementais**, validando build e suítes de testes ao final de cada etapa:

1. **Etapa 1 — Encerramento Seguro, Processos e Rede (`BUG-01`, `BUG-02`, `BUG-08`, `BUG-18`, `BUG-19`) — [Concluída]**
   - `BUG-01`, `BUG-02`, `BUG-18` e `BUG-19` corrigidos e cobertos por build + testes; `BUG-08` validado como já coberto no .NET 10 (`Tests/HttpFlow.Core/Program.cs:436-441`).
2. **Etapa 2 — Mesa de Som de Stems, DSP e Separação de Guitarras (`BUG-03`, `BUG-09`, `BUG-10`, `BUG-11`, `BUG-12`, `BUG-21`, `BUG-22`) — [Concluída]**
   - Corrigido cancelamento de fase no modo Timbre, sanitização de `NaN`/`Infinity`, EOF de `BufferedStemPlayback`, resiliência de cache/limpeza temporária, EOF do resampler e `--threads` do BANQUET.
3. **Etapa 3 — IA Musical, Ritmo e Notação MusicXML/PDF (`BUG-04`, `BUG-06`, `BUG-07`, `BUG-14`, `BUG-15`, `BUG-16`, `BUG-17`) — [Concluída]**
   - `highpass_cutoff_hz`/`LIMITE_FRAMES_PITCH_JSON` resolvidos dinamicamente em `analyze_music.py`, `PulseAt` e `MinimumSegmentIntervals` corrigidos em `RhythmAnalyzer`, acidentes isolados por oitava no PDF, ordem/cálculo de `<pedal>` e tipo de fatias no MusicXML corrigidos, e estado/limpeza da prévia PDF estabilizados.
4. **Etapa 4 — Concorrência e Resiliência do RAG/Base de Conhecimento (`BUG-05`, `BUG-13`, `BUG-23`) — [Concluída]**
   - `MusicKnowledgeStore` serializado via `SemaphoreSlim` por diretório raiz e temporários únicos (`Guid`), `MusicKnowledgeBaseWindow` com guarda `_busy`/`_isClosed` + `CancellationTokenSource`, `NoteId` incluído no hash de `ChunkId` (com deduplicação defensiva no BM25/Retriever) e `IndexSongEmbeddingsAsync` particionado em lotes.
5. **Etapa 5 — UI, Temas WPF e Polimento (`BUG-20`, `BUG-24`, `BUG-25`) — [Concluída]**
   - `EditorListBoxItemStyle` com chave em `ImageEditorTheme.xaml`, contraste corrigido no hover de `EditorPrimaryButtonStyle`, `CaretBrush` em `EditorTextBoxStyle`, `RenderTransformOrigin="0.5,0.5"` em `ArrowGlyph`, `NativeWindowStyle` em `NativeTheme.xaml`, `DragMove()` protegido contra `InvalidOperationException` nos 5 pontos e exclusão direta de rascunho em `ConsoleWindow`.

### Comandos de Validação por Etapa (PowerShell)

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT="1"
$env:DOTNET_NOLOGO="1"

# Build principal sem colidir com instância aberta do Panda
dotnet build "Maestrini Dev.csproj" --no-restore -p:OutDir="$env:TEMP\panda-verify-bin\"

# Suítes Core e WPF
dotnet test "Tests/MusicTutor.Core/MusicTutor.Core.Tests.csproj" --no-restore
dotnet test "Tests/MusicRhythm.Core/MusicRhythm.Core.Tests.csproj" --no-restore
dotnet test "Tests/PandaAi.Core/PandaAi.Core.Tests.csproj" --no-restore
dotnet test "Tests/TaskNotes/TaskNotes.Tests.csproj" --no-restore -p:OutDir="$env:TEMP\panda-verify-tasknotes\"
```

