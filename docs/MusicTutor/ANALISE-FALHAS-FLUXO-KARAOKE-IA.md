# Análise de falhas e plano de estabilização do karaokê e das IAs

Análise realizada em **27/12/2026**, na branch `developer`. A leitura começou no commit `7861681`, com dez alterações já no índice; ao concluir, essas mesmas alterações estavam integradas no commit `4a83457` (`Adiciona edição em grupo na prévia da partitura`). A aplicação compila, mas o fluxo ainda apresenta falhas de preservação de dados, validação, recuperação e integração dos testes. Recomendo resolver os itens P1 antes de considerar o fluxo estabilizado.

Esta entrega contém análise, diagnósticos e planejamento. Nenhum arquivo de implementação ou teste existente foi corrigido. As alterações previamente preparadas pelo usuário foram preservadas.

## 1. Escopo e grau de certeza

Foram examinados os caminhos de entrada por WAV, pacote e abas; download/separação; reconhecimento de letra; CTC e sílabas; notas vocais; notas, acordes e ritmo instrumentais; partes da música; Maestro; revisão manual; ondas; edição temporal da partitura; exportação; salvamento e recuperação.

As evidências são classificadas como:

- **Reproduzido:** comportamento observado em execução local com dados de diagnóstico.
- **Confirmado por código:** condição identificada diretamente no caminho de execução; a reprodução completa pela interface ainda precisa entrar na regressão.
- **Risco a homologar:** cenário plausível cujo impacto ou frequência não foi medido nesta análise.

P1 significa perda ou substituição indevida de trabalho, recuperação comprometida ou bloqueio de validação/entrega. P2 significa comportamento inconsistente ou limitação relevante que precisa ser corrigida e testada. Não foi demonstrada uma falha P0 nesta rodada.

Os testes próprios usaram silêncio local e texto de diagnóstico. Os diagnósticos de ambiente consultaram dependências e serviços locais. Não houve download de música, execução de análises sobre gravações externas ou medição de precisão musical em repertório real.

## 2. Resultado das verificações

| Verificação | Resultado | Interpretação |
|---|---|---|
| Compilação Release da aplicação, com saída isolada | Passou; 0 erros e 0 avisos | O código atual da aplicação compila. Isso não implica aprovação do fluxo WPF. |
| Execução padrão de MusicTutor.Core | Interrompeu após 174 verificações aprovadas | O teste de recuperação cria duas trilhas com o mesmo ID e falha na validação ao salvar. |
| Grupos do núcleo executados isoladamente | 22 de 24 grupos passaram; 370 verificações aprovadas | A execução isolada permite encontrar falhas posteriores à interrupção da suíte padrão. Não substitui sua aprovação. |
| Grupo StemMixerSessionChecks | Falhou | A fixture duplica `TrackId`; não há evidência, neste teste, de falha de recuperação de duas trilhas com IDs distintos. |
| Grupo MediaConverterChecks | Falhou | O FFmpeg encontrado no workspace não é um executável: é um ponteiro Git LFS de 134 bytes. |
| Suíte Karaoke.Windows | Não executou | Erros de compilação em `Program.cs:573–574`: CS1040, CS1003 e CS1026. |
| Python: análise musical | 6 testes passaram | Contratos cobertos por `test_analyze_music.py`. |
| Python: pesos Demucs | 6 testes passaram | Contratos cobertos por `test_demucs_weights.py`. |
| Descoberta completa Python no Python padrão | 12 testes executados passaram; 2 módulos não importaram | Falta `soundfile` para os testes Banquet e timbres. |
| Descoberta completa Python na `.venv` Windows | 12 testes executados passaram; 2 módulos não importaram | Falta `numpy`; essa `.venv` não representa os ambientes WSL da aplicação. |
| Diagnósticos próprios | Dez verificações focadas, R01–R10 | Cobrem nove comportamentos defeituosos; R02 e R08 demonstram a entrada e o impacto do mesmo problema. |

Os 24 grupos isolados incluem acordes, pacotes, voz, letras, exportação, partitura, revisão, mixagem, ondas, referências e integração simulada. Os modos `live` dessas suítes não foram ativados.

### Estado dos ambientes de IA

| Componente | Observação desta execução | Limite da conclusão |
|---|---|---|
| SwiftF0, PESTO, Chordino, BTC e Basic Pitch | Diagnóstico declarou os cinco disponíveis | Não foi medida a precisão nem a execução completa de cada modelo sobre uma gravação. |
| Motor de piano | Indisponível: falta `piano_transcription_inference` | A opção pode ser selecionada, mas falhará neste ambiente. |
| Faster Whisper, wav2vec2/Transformers e Pyphen | Diagnóstico sem avisos; caches Whisper e CTC português/inglês encontrados | Presença em cache não prova integridade ou qualidade do alinhamento. Espanhol não apareceu entre os caches CTC detectados. |
| Demucs | Importação das dependências passou | O health não carrega todos os pesos de cada modelo. |
| Beat This | `--describe` passou no ambiente de ritmo | Não foi executado `--check-checkpoint` nesta rodada. |
| MSAF/Foote | `--describe` passou | Não foi validada a segmentação musical real. |
| Maestro/Ollama | Serviço respondeu; modelos `qwen3:8b` e `qwen3:4b` listados | Não foi solicitado um novo resumo de música. |
| FFmpeg Windows | Arquivo LFS ainda não materializado | Pode bloquear conversões e o fallback de MP3. Isso é separado do FFmpeg utilizado no WSL. |

Logs e fontes dos diagnósticos estão em [artifacts/karaoke-audit-2026-12-27](../../artifacts/karaoke-audit-2026-12-27/). Essa pasta é um artefato local ignorado pelo Git; não estará disponível em outro clone sem ser compartilhada separadamente.

## 3. Mapa do fluxo e contratos que precisam ser preservados

```mermaid
flowchart TD
    A[WAV fornecido ou pacote Panda] --> B[Aba e identidade das trilhas]
    B --> C[Separação Demucs opcional]
    B --> D[Áudio e ajustes da mesa]
    C --> D
    D --> E[Whisper e alinhamento CTC]
    E --> F[Sílabas e vínculos de letra]
    D --> G[SwiftF0 ou PESTO]
    D --> H[Notas instrumentais, acordes e Beat This]
    D --> I[Partes por MSAF/Foote]
    F --> J[Revisões e rascunhos]
    G --> J
    H --> J
    I --> K[Contexto do Maestro]
    J --> K
    J --> L[Ondas, reprodução e partitura]
    J --> M[JSON revisado e pacote Panda]
    D --> N[Exportação de áudio]
    J --> O[Recuperação das abas]
    O --> B
```

Os contratos centrais são: resultado pertence à aba, trilha e versão de áudio que o originaram; reanálise não apaga revisão ou rascunho; cancelar não publica resultado incompleto como ativo; salvar produz algo reabrível; erro de entrada não altera o documento ativo; tempo de fonte, tempo da mesa e relógio audível são explicitamente distintos.

Já existem mecanismos úteis: troca temporária de arquivos, IDs persistentes de trilha, histórico de análises, referências vocais, preservação de vários resultados anteriores e projeção de eventos para a mesa. A estabilização deve completar esses mecanismos.

## 4. Falhas identificadas

### F01 — P1 — Arquivos de letra e afinação colidem entre WAVs da mesma pasta

**Reproduzido: R01.** `KaraokeSynchronizer.DefaultSidecarPath` retorna sempre `lyrics.karaoke.json` na pasta do WAV. `VocalPitchAnalyzer.DefaultSidecarPath` faz o mesmo com `vocals.pitch.json`.

Ao salvar as análises de `voz-a.wav` e `voz-b.wav` na mesma pasta, os dois apontam para os mesmos arquivos. No diagnóstico, recarregar a letra da voz A retornou o texto salvo para a voz B. Os caminhos de afinação também foram iguais. As cópias isoladas da recuperação reduzem o problema naquele caminho, mas não protegem WAVs locais arbitrários.

**Correção planejada:** identificar auxiliares por fonte, usando nome exclusivo e identidade do áudio; armazenar o hash da fonte nos metadados; migrar o formato legado apenas quando sua associação for inequívoca. Validar a identidade antes do carregamento automático.

**Aceitação:** dois WAVs na mesma pasta, inclusive com nomes semelhantes, mantêm letras e referências independentes após análise, fechamento, reabertura e exportação.

Evidência: [KaraokeLyrics.cs](../../Services/MusicTutor/KaraokeLyrics.cs), linha 65; [KaraokeVocalPitch.cs](../../Services/MusicTutor/KaraokeVocalPitch.cs), linha 83; carregamento automático em [StemMixerWindow.Karaoke.cs](../../Windows/StemMixerWindow.Karaoke.cs), linha 105.

### F02 — P1 — Aplicar sílabas substitui o rascunho de letra ainda não realinhado

**Reproduzido: R10.** `ApplySyllableDocument` chama `ApplyKaraokeDocument`, que reescreve `KaraokeEditorBox.Text` com a letra sincronizada. O diagnóstico colocou um rascunho diferente no editor e aplicou uma atualização apenas de metadados: o editor voltou a mostrar o texto sincronizado.

Há captura anterior para o histórico musical nesse caminho, mas o rascunho ativo é substituído sem solicitação e pode ser salvo assim. Preservar palavras e seus tempos não garante preservar o texto temporário do editor.

**Correção planejada:** separar aplicação da letra sincronizada de atualização do editor de rascunho. No enriquecimento silábico, manter texto, visibilidade e estado pendente do rascunho. Compartilhar essa regra com o fluxo de análise completa.

**Aceitação:** reconhecer sílabas e executar análise completa preservam exatamente um rascunho não realinhado; salvar e reabrir também o preservam.

Evidência: [StemMixerWindow.Syllables.cs](../../Windows/StemMixerWindow.Syllables.cs), linha 36; [StemMixerWindow.Karaoke.cs](../../Windows/StemMixerWindow.Karaoke.cs), linha 628.

### F03 — P1 — JSON de letra inválido entra no estado ativo e quebra a atualização da interface

**Reproduzido: R02 e R08.** `TryLoadAsync` verifica essencialmente se `Lines` existe. Um documento com `Words = null` e `Warnings = null` foi aceito. Ao aplicá-lo, ocorreu `NullReferenceException`, depois de `_karaokeDoc` já ter sido substituído pelo documento inválido.

O problema também afeta a fronteira com o worker: `WslLyricsService.DeserializeJson` verifica sintaxe de JSON, mas não valida o contrato completo do documento antes de salvá-lo e retorná-lo.

**Correção planejada:** validador único para esquema, campos obrigatórios, duração, ordenação, limites de frases/palavras/sílabas, confiança e tamanho máximo. Executá-lo nas entradas do worker, auxiliares e pacotes. Construir a atualização antes de atribuir `_karaokeDoc`.

**Aceitação:** cada documento inválido é recusado com erro específico; letra, rascunho, revisão e interface anteriores permanecem utilizáveis. Arquivos locais também devem respeitar limite de bytes e eventos antes de uma leitura integral.

Evidência: [KaraokeLyrics.cs](../../Services/MusicTutor/KaraokeLyrics.cs), linha 202; [WslLyricsService.cs](../../Services/MusicTutor/WslLyricsService.cs); [StemMixerWindow.Karaoke.cs](../../Windows/StemMixerWindow.Karaoke.cs), linha 628.

### F04 — P1 — Recuperação não tenta a cópia anterior para certos manifestos semanticamente inválidos

**Reproduzido: R04.** Foi criado um `workspace.json` com versão 2 e um `.previous` válido de versão 1. `LoadAsync` lançou `InvalidDataException` sem tentar a cópia anterior.

A cláusula de tratamento inclui `JsonException`, `IOException` e `NotSupportedException`. Nesse runtime, `InvalidDataException` não deriva de `IOException`, fato também verificado no diagnóstico. Assim, JSON truncado e JSON bem formado com conteúdo incompatível seguem caminhos diferentes.

Há um risco adicional na rotação: `SaveAsync` copia o manifesto atual sobre `.previous` sem verificar se o atual é recuperável. Esse segundo cenário não foi reproduzido nesta rodada.

**Correção planejada:** tratar falhas de contrato como motivo para tentar a cópia anterior; preservar cancelamento; validar candidatos antes da promoção; conservar a última geração comprovadamente íntegra.

**Aceitação:** versão incompatível, `Tabs = null`, limites excedidos e JSON truncado tentam o backup; o próximo salvamento não elimina a última cópia válida.

Evidência: [KaraokeWorkspaceStore.cs](../../Services/MusicTutor/KaraokeWorkspaceStore.cs), linhas 50 e 100–104.

### F05 — P1 — Tentar importar outro pacote apaga o histórico antes de validar a operação

**Reproduzido: R06.** `ImportKaraokePackageCoreAsync` invalida editores e limpa desfazer/refazer antes de verificar `_packageSaving`, disponibilidade do botão e estado de fechamento. Com salvamento marcado como ativo, a importação foi recusada, mas o histórico caiu de uma entrada para zero.

Por código, a tentativa de importar um pacote inválido também começa descartando o histórico. Os editores são retirados do registro antes de se confirmar a substituição; o impacto sobre rascunhos abertos precisa de regressão específica.

**Correção planejada:** verificar elegibilidade primeiro; capturar rascunhos; importar e validar o candidato; somente então efetivar a troca e invalidar o contexto anterior. O histórico deve mudar junto com a substituição confirmada.

**Aceitação:** importação recusada, arquivo inexistente, pacote inválido ou erro de leitura preservam histórico, editores e dados atuais.

Evidência: [StemMixerWindow.Karaoke.cs](../../Windows/StemMixerWindow.Karaoke.cs), linhas 494–500; [StemMixerWindow.EventReview.cs](../../Windows/StemMixerWindow.EventReview.cs), método `InvalidateEventEditors`.

### F06 — P1 — É possível salvar um pacote que o próprio importador rejeita

**Reproduzido: R03.** Um documento de letra não nulo com `Lines = []` foi exportado com sucesso. O manifesto recebeu versão 1 porque a escolha considera a existência do objeto e o índice vocal. O importador rejeitou esse mesmo pacote por não conter uma letra sincronizada válida.

O cenário é relevante para silêncio, ausência de voz e resultados vazios de reconhecimento. Não é necessário corromper manualmente o ZIP para ocorrer a incompatibilidade de contratos.

**Correção planejada:** decidir a versão pelo conteúdo validado; representar explicitamente sessão instrumental/sem letra ou impedir a exportação incompatível antes da substituição do destino. Compartilhar a validação entre exportador e importador.

**Aceitação:** todo pacote que termina como salvo pode ser reaberto. Cobrir documento nulo, vazio, voz sem palavras, rascunho sem alinhamento e pacote instrumental.

Evidência: [KaraokePackageExporter.cs](../../Services/MusicTutor/KaraokePackageExporter.cs), linha 57; [KaraokePackageImporter.cs](../../Services/MusicTutor/KaraokePackageImporter.cs), linha 59.

### F07 — P2 — A análise completa não participa do cancelamento e da espera comuns

**Reproduzido parcialmente: R07; lacuna confirmada por código.** O cancelamento do diálogo completo atua em `_fullAnalysisCancellation`. Entretanto, `CancelKaraokeWork`, as listas de tarefas aguardadas no fechamento e a preparação de recuperação não registram a execução completa. No diagnóstico, chamar o cancelamento comum manteve seu token sem cancelamento.

Isso demonstra a falta de integração, não prova que um processo órfão ocorreu ao fechar normalmente o diálogo. O comportamento real durante encerramento do aplicativo, importação externa e troca de contexto ainda precisa de teste controlado.

**Correção planejada:** registrar a tarefa e seu token no mesmo controle de operações da sessão; cancelar e aguardar todas as operações antes da troca ou liberação de recursos; manter a decisão de preservar etapas já concluídas explícita.

**Aceitação:** fechar, substituir sessão e cancelar durante qualquer etapa não deixam workers vinculados à sessão anterior nem aplicam resultados depois da invalidação de contexto.

Evidência: [StemMixerWindow.FullAnalysis.cs](../../Windows/StemMixerWindow.FullAnalysis.cs), linhas 44–50; [StemMixerWindow.Karaoke.cs](../../Windows/StemMixerWindow.Karaoke.cs), linha 667; [StemMixerWindow.xaml.cs](../../Windows/StemMixerWindow.xaml.cs), linha 437; [StemMixerWindow.Workspace.cs](../../Windows/StemMixerWindow.Workspace.cs), método `PrepareWorkspaceSnapshotAsync`.

### F08 — P2 — Referências vocais inválidas são aceitas como carregadas

**Reproduzido: R05.** Foi aceita uma referência com passo negativo, ponto em 0 Hz, confiança 2 e pontos fora de ordem. `TryLoadAsync` verifica a presença de `Points`, mas não suas invariantes.

As buscas temporais usam ordenação e a avaliação usa frequências positivas. A aceitação pode produzir alvos incoerentes, placar inválido e gráficos enganosos. O diagnóstico confirmou a aceitação, sem afirmar que todos esses efeitos apareceram simultaneamente.

**Correção planejada:** validar versão, duração, passo, ordenação, faixa temporal, frequências, confiança e consistência entre Hz/MIDI. Definir regras de normalização e rejeição; não corrigir silenciosamente uma referência sem preservar a origem.

**Aceitação:** arquivos inválidos não substituem a referência atual; referências válidas mantêm as mesmas buscas e resultados após salvar/reabrir.

Evidência: [KaraokeVocalPitch.cs](../../Services/MusicTutor/KaraokeVocalPitch.cs), linha 331.

### F09 — P2 — Ausência de proposta silábica remove divisões anteriores válidas

**Reproduzido: R09.** `PrepareAugmentation` preserva as sílabas antigas quando recebe uma proposta inválida, mas considera `Syllables = null` um resultado válido. Uma palavra com duas sílabas anteriores terminou sem nenhuma ao receber uma resposta sem proposta.

O worker remove a proposta da palavra quando não consegue obter um alinhamento confiável. Portanto, falta de evidência nova pode apagar informação anterior útil.

**Correção planejada:** distinguir proposta válida, proposta rejeitada e ausência de proposta. Preservar a divisão anterior nos dois últimos casos; uma ação explícita de limpeza pode ter semântica própria.

**Aceitação:** resultado parcial enriquece somente as palavras aprovadas pelo validador e mantém as demais divisões anteriores, informando quantas foram preservadas.

Evidência: [KaraokeSyllableAlignment.cs](../../Services/MusicTutor/KaraokeSyllableAlignment.cs), linhas 19 e 49; [transcribe_lyrics.py](../../Tools/MusicAudio/transcribe_lyrics.py), função `_attach_syllables`.

### F10 — P1 — “Salvar sessão” captura menos estado que “Salvar pacote”

**Confirmado por código.** `SaveSession_Click` monta sua própria captura. Não chama `CaptureEditorDrafts` nem inclui `ViewLayout = CaptureViewLayout()`. Já `CapturePackageSession`, usado pelo pacote e pela recuperação, faz essas capturas.

Com um editor aberto, alterações ainda não aplicadas podem existir apenas no editor: `DraftChanged` marca o pacote como alterado, mas não copia imediatamente o rascunho para `Review.Drafts`. O `.pandamix` pode salvar estado anterior e perder preferências da partitura, filtros e encaixe. O efeito completo deve ser reproduzido pelo comando real após reparar a suíte WPF.

**Correção planejada:** usar uma captura comum e definir claramente o que cada formato garante. Se `.pandamix` continuar dependendo de arquivos auxiliares, atualizar ou referenciar a versão correta de letra e afinação; não prometer a mesma portabilidade do `.panda` sem implementá-la.

**Aceitação:** tabela aberta e editada, layout personalizado e preferências de partitura sobrevivem a salvar sessão e reabrir. O teste deve verificar os dados, não apenas a existência do arquivo.

Evidência: [StemMixerWindow.xaml.cs](../../Windows/StemMixerWindow.xaml.cs), linhas 125–153; [StemMixerWindow.Package.cs](../../Windows/StemMixerWindow.Package.cs), método `CapturePackageSession`; [StemMixerWindow.EventReview.cs](../../Windows/StemMixerWindow.EventReview.cs), evento `DraftChanged`.

### F11 — P1 — Os testes não formam uma barreira reproduzível de entrega

**Confirmado por comandos e tentativa de execução.** `.gitignore:401` ignora `Tests/` inteiro; `git ls-files Tests` não listou arquivos. Assim, as suítes locais não acompanham um clone normal.

Além disso, `Tests/Run-Validation.ps1` não inclui `Karaoke.Windows`. `ReviewedLeadSheetChecks` não aparece na execução padrão de `MusicTutor.Core/Program.cs`; outros grupos relevantes são acessados apenas por opções específicas. O erro de sintaxe WPF ficou fora do caminho padrão de validação.

**Correção planejada:** versionar fontes, projetos e fixtures pequenas dos testes, mantendo saídas e mídias grandes ignoradas; corrigir a string com aspas inválidas em `Karaoke.Windows/Program.cs:573`; dar IDs distintos à fixture de recuperação; integrar grupos de karaokê, partitura e WPF ao comando de validação.

**Aceitação:** um clone limpo executa o mesmo conjunto documentado; falha de compilação WPF impede aprovação; cenários com a mesma fonte WAV e IDs de trilha distintos passam, e IDs duplicados continuam sendo rejeitados intencionalmente.

### F12 — P1 para a entrega atual — Dependências selecionáveis não estão prontas

**Reproduzido no ambiente.** O health do piano retornou ausência de `piano_transcription_inference`. O FFmpeg Windows contém o cabeçalho de ponteiro LFS e falha ao iniciar. O resolvedor de FFmpeg usa existência do arquivo e pode escolher esse arquivo antes de uma alternativa válida no PATH.

Esses achados não invalidam o diagnóstico dos outros motores no WSL. Também não justificam instalar pacotes no Python Windows aleatório: o aplicativo usa ambientes WSL separados por finalidade.

**Correção planejada:** preflight por operação e ambiente; materialização e verificação dos artefatos da distribuição; diagnóstico do executável de conversão; opção de piano condicionada ao estado real ou erro antecipado que identifique seu ambiente.

**Aceitação:** testar `ffmpeg -version`, carga do motor/checkpoint escolhido e dependências do mesmo Python usado pela aplicação. Uma publicação não pode passar apenas porque existe um arquivo chamado `ffmpeg.exe`.

Evidência: [MusicWslConfiguration.cs](../../Services/MusicTutor/MusicWslConfiguration.cs); [FfmpegMediaConverterService.cs](../../Services/Media/FfmpegMediaConverterService.cs), linha 106; logs `health`, `isolated` e `wpf` da auditoria.

### F13 — P2 — A análise completa e a análise individual podem usar mixagens diferentes

**Confirmado por código.** No fluxo completo, acordes e Maestro forçam `Muted = false` e `Solo = false`; a estrutura recebe `includeAllTracks: true`. O caminho individual de acordes captura os controles atuais da mesa.

Assim, analisar a mesma aba por dois comandos pode usar fontes diferentes sem uma escolha explícita do usuário. `Enabled` e níveis continuam sujeitos ao estado capturado, portanto “todos os instrumentos” também não equivale necessariamente a restaurar a gravação original.

**Correção planejada:** declarar uma política de entrada: mixagem audível, trilhas habilitadas sem mute/solo, ou fontes selecionadas. Mostrar a escolha e registrar quais faixas, ajustes e identidade da mixagem foram efetivamente usados.

**Aceitação:** com voz mutada e baixo em solo, os dois comandos produzem a mesma identidade de entrada quando a política é igual; quando for diferente, a interface e o histórico explicam a diferença.

Evidência: [StemMixerWindow.FullAnalysis.cs](../../Windows/StemMixerWindow.FullAnalysis.cs), linhas 100, 122 e 129; [StemMixerWindow.Chords.cs](../../Windows/StemMixerWindow.Chords.cs), método `AnalyzeKaraokeChordsAsync`.

### F14 — P2 — O contexto complementar do Maestro pode ser cortado no meio do JSON

**Confirmado por código.** `detail` é serializado e depois reduzido com `detail[..3000]`. O texto pode terminar no meio de um campo, número ou string. Como é passado como contexto textual, isso não implica falha do parser externo, mas fornece informação parcial e possivelmente ambígua ao modelo.

O contexto estruturado principal continua sendo enviado separadamente. Portanto, a falha está na integridade e na sinalização do suplemento, não em afirmar que o Maestro recebe zero contexto musical.

**Correção planejada:** selecionar e resumir dados antes da serialização; impor orçamento por itens/seções; informar contagens omitidas e falhas das etapas. Considerar o custo do contexto principal e das referências no mesmo orçamento.

**Aceitação:** contexto máximo mantém estrutura válida, informa omissões e permite distinguir dado ausente, etapa não executada e falha. O Maestro continua apresentando estimativas e fontes como tais.

Evidência: [StemMixerWindow.FullAnalysis.cs](../../Windows/StemMixerWindow.FullAnalysis.cs), linhas 132–140; [MaestroSongSummary.cs](../../Services/MusicTutor/MaestroSongSummary.cs), método `GenerateAsync`.

### F15 — P2 — Reconhecimento/alinhamento de letras contorna a fila compartilhada de inferência

**Confirmado por código.** Análise musical, separação e workers rítmicos entram em mecanismos de inferência que usam o agendador compartilhado. Reconhecimento, realinhamento e sílabas em `WslLyricsService` chamam diretamente `PetProcessRunner.RunAsync`, sem o mesmo escopo de inferência.

O sequenciamento da análise completa reduz concorrência dentro daquele diálogo. Entretanto, outra aba ou ferramenta pode iniciar modelos pesados ao mesmo tempo. O pico real de memória não foi medido.

**Correção planejada:** colocar os jobs pesados de letra no mesmo orçamento de recursos e telemetria; separar diagnósticos leves de inferência; evitar adquirir o mesmo slot duas vezes em operações compostas.

**Aceitação:** com um slot configurado, Whisper/CTC, Demucs, notas, ritmo e Maestro obedecem ao limite; cancelar um job na fila não lança o worker depois.

Evidência: [WslLyricsService.cs](../../Services/MusicTutor/WslLyricsService.cs), linhas 88, 140 e 172; [PetProcessRunner.cs](../../Services/PetAi/PetProcessRunner.cs), método `RunInferenceAsync`; [InferenceRun.cs](../../Services/PetAi/InferenceRun.cs), linha 188.

## 5. Riscos adicionais que exigem homologação

| Área | Base observada e falha possível | Validação e encaminhamento |
|---|---|---|
| Áudio local sem indicação de voz | A descoberta automática procura nomes exatos `vocals`, `vocal` e `voz`. Um WAV com outro nome pode abrir sem habilitar letra/voz. | Definir seleção explícita da trilha vocal; testar WAV completo, stem renomeado e múltiplas vozes. Confirmar se o comportamento atual é intencional antes de alterá-lo. |
| Concorrência e retorno tardio | Há guards diferentes em handlers e campos separados de tarefas. `AppendWavTracksAsync`, por exemplo, não verifica todos os estados consultados por `CanChangeAnalysis`. | Matriz de operações permitidas; job vinculado a aba, trilha, geração e hash; teste com worker controlado que conclui depois da troca. |
| Identidade da fonte durante análise | A análise instrumental calcula hash antes do processamento; o caminho direto usado pelo karaokê não faz a mesma pós-verificação presente na variante de cache. | Alterar/substituir fonte durante execução e recusar associação do resultado à identidade antiga. Preferir snapshot imutável do áudio. |
| Alinhamento CTC longo | O Viterbi aloca matrizes para todos os frames e tokens; realinhamento manual junta a letra inteira. Inferência em blocos de 30 s não limita essas matrizes. | Estimar custo antes de alocar; alinhar por janelas/frases; medir RAM, tempo e cancelamento para 1, 5, 10 e 30 minutos. |
| Limites de persistência | Histórico e referências crescem, enquanto a sessão tem teto de 64 MiB e o workspace de 128 MiB. O fechamento depende de salvar a recuperação. | Gerar históricos extensos, medir tamanho e permitir arquivamento/compactação sem destruir originais. Avisar antes do limite. |
| Armazenamento e backup | Áudios de pacotes, downloads, separações e recuperação são conservados. Não foi identificada uma política central de retenção nesses caminhos. | Medir crescimento; coletar somente arquivos sem referências, preservando manifestos atuais, anteriores e exportações em andamento. |
| Ponteiros e arquivos binários | O FFmpeg já demonstra que existência não basta para validar artefatos locais. Checkpoints e outros recursos podem sofrer o mesmo problema. | Preflight de assinatura/formato/carga mínima e verificação da publicação em máquina limpa. |
| Grade e tempo musical | O karaokê deriva BPM de intervalos e usa grade constante em vários pontos. A base de ritmo possui estrutura mais rica para andamento variável. | Testar rubato, meio/dobro do BPM, anacruse, 3/4, 6/8 e mudanças de andamento; indicar quando a grade for aproximação. |
| Revisão de letra e proveniência | `LyricsRevision` calcula hash do documento inteiro, incluindo avisos e latência. Metadados diferentes podem invalidar vínculos de conteúdo igual. | Separar revisão semântica da letra de metadados da execução; testar atualização somente de avisos/latência e migração de vínculos. |
| Formas de onda e gráfico vocal | A atualização é a cada 33 ms; o gráfico limpa e recria elementos e percorre pontos da referência desde o início. | Medir uso de CPU, pausas de GC e atraso de UI com música longa e várias ondas abertas; indexar por tempo e reutilizar elementos. |
| Microfone e placar | Latência de entrada estimada em 140 ms, latência de saída por preset e validade de leitura de até 260 ms. O placar é atualizado por tick de interface. | Calibrar dispositivos; contar amostras novas ou duração efetiva; testar silêncio, captura interrompida, Bluetooth, troca de dispositivo e leitura antiga. |
| Partitura e edição temporal recente | Arraste simples/em grupo, bordas, seleção mista, versões simplificadas e conversões fonte/mesa compartilham vários callbacks. | Regressão pela UI real após reparar a suíte: Alt, Esc, Ctrl/Shift, desfazer/refazer, corte, offset e uma sílaba ligada a várias notas. |
| Importação de pacote grande | Extração não recebe `CancellationToken`, admite até 20 GiB e não verifica espaço livre antes da cópia integral. | Cancelar durante extração, simular disco cheio e interrupção; limitar recursos por etapa e preservar a aba atual. |
| Precisão dos modelos | Disponibilidade, JSON válido e teste com silêncio não medem acerto musical. | Corpus autorizado e anotado manualmente; métricas por motor, instrumento, idioma e tipo de gravação. |

O custo apenas das duas matrizes principais do Viterbi é aproximadamente `frames × (2 × tokens + 1) × 12 bytes`. Como exemplo de dimensionamento, 15.000 frames e 2.500 tokens exigem cerca de 0,84 GiB nessas matrizes, sem contar modelo, áudio, emissões e outras estruturas. É uma estimativa derivada dos tipos alocados, não um benchmark executado.

## 6. Plano de execução priorizado

| Etapa | Entrega concreta | Dependência | Critério para concluir |
|---|---|---|---|
| 1. Tornar a validação reproduzível | Fontes de teste versionadas; string WPF e fixture de IDs corrigidas; grupos relevantes integrados ao comando principal | Nenhuma | Clone limpo compila aplicação e testes; falhas reais são reportadas com código de saída correto. |
| 2. Proteger trabalho e recuperação | Corrigir F01–F06 e F09; validar antes de atribuir; unificar contratos de pacote; manter backup íntegro | Testes focados da etapa 1 | R01–R06, R08–R10 passam com os comportamentos esperados; falha de entrada não altera documento anterior. |
| 3. Unificar captura e operações | Corrigir F07, F10 e F15; registrar tarefas/token por sessão; captura única de estado | Etapa 2 | Fechamento e substituição aguardam jobs; pacote, sessão e recuperação preservam seus contratos documentados. |
| 4. Validar entradas das IAs e preflight | Corrigir F08 e F12; validar resultados musicais; verificar motores/checkpoints e política de mixagem F13 | Etapas 1 e 3 | Falta de dependência é detectada antes do job; resultado inválido não vira ativo; fontes efetivas ficam registradas. |
| 5. Estabilizar revisão, relógios e partitura | Regressão de conversões, vínculos, grade, arraste e histórico; separar revisão da letra de metadados | Etapas 2 e 3 | Um evento mantém ID, intervalo e vínculo esperados após edição, desfazer/refazer, corte e salvar/reabrir. |
| 6. Melhorar contexto e desempenho | Corrigir F14; limitar CTC; controlar crescimento de histórico; otimizar gráfico | Medições e contratos anteriores | Contexto íntegro e omissões explícitas; orçamento de memória/UI validado em cenários documentados. |
| 7. Homologar precisão e distribuição | Corpus anotado; testes reais de motores; publicação em Windows limpo com WSL configurado | Etapas anteriores | Métricas e limitações publicadas; pacote de exemplo reabre; sem binários LFS pendentes nem dependências implícitas. |

Cada etapa deve produzir uma alteração revisável e testes que demonstrem o problema observado. Não é necessário reescrever toda a janela antes de corrigir as falhas de dados. A extração de um serviço de operações e de uma captura única pode ser incremental.

### Contrato proposto para uma operação de análise

Registrar, no mínimo, `operationId`, ID da aba/sessão, `trackId` quando aplicável, geração do documento, identidade do áudio ou da mixagem, parâmetros efetivos, versão/identidade do motor, tarefa, token e estado final.

O ciclo deve ser: validar precondições → capturar entrada imutável → aguardar recurso → executar → validar resultado → conferir contexto → arquivar origem → atualizar proposta ou resultado ativo conforme a política → persistir. Falha ou cancelamento precisam ter transição definida em cada uma dessas fases.

Estados recomendados para o acompanhamento são aguardando recurso, executando, validando, concluído, parcial, falhou, cancelado e descartado por mudança de contexto. “Pulada porque já existe” deve ser distinguível de “análise executada com sucesso”.

## 7. Matriz mínima de regressão

| Grupo | Casos obrigatórios | Invariante |
|---|---|---|
| Entrada | WAV mono/estéreo, nomes acentuados, arquivo vazio, truncado, não WAV e fonte removida | Não substituir estado atual antes de validar. |
| Identidade | Dois WAVs na mesma pasta; mesmo WAV em duas trilhas; trilha renomeada/reordenada | Auxiliares por fonte e dados de revisão por ID de trilha. |
| Letra | Sem voz, letra vazia, idioma incorreto, CTC ausente, rascunho não realinhado | Estado vazio é explícito e rascunho não é apagado. |
| Sílabas | Proposta válida, inválida, ausente, parcial; melisma; acento combinante; caractere fora do plano básico Unicode | Texto e faixas UTF-16 corretos; preservar proposta anterior quando a nova não é utilizável. |
| Referência vocal | Pontos fora de ordem, Hz zero, passo inválido, silêncio, sobreposição e troca de motor | Contrato validado e revisão aplicada preservada. |
| Instrumentos | Falha em uma de três etapas; reanálise de apenas notas/acordes/ritmo; piano ausente | Histórico correto e falhas parciais sem apagar os outros tipos. |
| Mixagem | Mute, solo, disabled, ganho, pan, cortes, offset, fade e master | Entrada efetiva identificada e política consistente. |
| Concorrência | Reconhecer letra e separar em outra aba; importar/excluir durante job; resultado atrasado | Nenhum resultado aplicado à aba ou fonte errada. |
| Cancelamento | Na fila, durante Python, validação, extração e fechamento | Nenhum worker continua indevidamente; saída anterior permanece válida. |
| Revisão | Editor aberto, rascunho, revisão aplicada e nova proposta; troca de letra só em metadados | Aprovações e vínculos invalidam apenas quando necessário. |
| Relógios | Início/fim do corte, offset, latência, seek parado/tocando e loop | Mesma posição musical em letra, acorde, onda e partitura. |
| Partitura | Arraste, bordas, grupo misto, Alt, Esc, undo/redo, versão simplificada, sílaba ligada a várias notas | Um gesto é atômico e não desloca eventos não selecionados. |
| Persistência | `.panda`, `.pandamix`, recuperação, destino sem permissão, disco cheio e fonte ausente | Salvo significa reabrível segundo o contrato do formato; original protegido em falha. |
| Recuperação | JSON truncado, versão inválida, backup válido e áudio faltante | Última geração íntegra preservada e erro acionável. |
| Limites | Sessão longa, várias ondas, 64 abas, histórico próximo de 64/128 MiB | Sem bloqueio indefinido ou perda silenciosa. |
| Publicação | Clone limpo, Git LFS pendente, Python/checkpoint ausente e WSL indisponível | Diagnóstico antecipado e distribuição verificável. |

Para precisão, medir erros de início/fim de palavras e sílabas contra anotação humana; notas vocais com detecção de voz e erros de oitava; notas instrumentais por ataque/duração; acordes ponderados por duração; batidas/downbeats por tolerância temporal. Os valores aceitáveis devem ser definidos com um corpus representativo antes de prometer precisão ao usuário. Uma única gravação e silêncio sintético não bastam para isso.

## 8. Observabilidade e conclusão de homologação

Registrar por etapa: duração do áudio, espera, carregamento, processamento, validação, memória quando disponível, versão do worker/modelo, quantidade de eventos, avisos, falhas parciais e motivo de descarte. Correlacionar esses dados com a identidade da sessão e da entrada, evitando gravar desnecessariamente texto integral de letra nos logs de diagnóstico.

A liberação do fluxo deve exigir compilação e suítes completas aprovadas, correção das falhas P1, reprodução dos cenários de dados e recuperação, encerramento sem operações pendentes e uma rodada separada de precisão musical. Os diagnósticos desta análise sustentam a priorização, mas não constituem homologação de dispositivo de áudio, de todos os checkpoints ou de qualidade dos modelos.

Os arquivos centrais para começar são `KaraokeLyrics.cs`, `KaraokeVocalPitch.cs`, `KaraokeSyllableAlignment.cs`, `KaraokeWorkspaceStore.cs`, os importadores/exportadores e os parciais `Karaoke`, `Package`, `Sessions`, `Workspace`, `FullAnalysis` e `EventReview` da janela da mesa.

## 9. Status de estabilização implementada

Após o commit `3156be8`, foram concluídas as correções residuais e melhorias estruturais previstas nas Etapas 1 a 6:

- **Fechamento dos itens F01–F15:** `source_sha256` nos sidecars de letra e afinação com validação na leitura e migração inequívoca de arquivos legados (`TryLoadForSourceAsync`); pós-verificação SHA-256 nos jobs de letra e afinação; validação estrita de sílabas e limites máximos em `KaraokeSynchronizer.Validate`; contagem explícita de divisões silábicas preservadas por ausência de proposta em `KaraokeSyllableAlignment.PrepareAugmentation`; preflight assíncrono do motor de piano em `KaraokeDetectionSettingsWindow` e verificação real `ffmpeg -version` (`FfmpegMediaConverterService.VerifyExecutableAsync`); política explícita de mixagem (`audible` / `all_enabled`) com identidade determinística; e orçamento progressivo do contexto complementar do Maestro em JSON válido (`PergunteAoMaestroIa.BuildSupplementalAnalysisContext`).
- **Melodia vocal única e encaixe na letra:** separação estritamente monofônica sem sobreposição (`MusicEventReview.SeparateMonophonicNotes`), encaixe automático em sílabas/palavras (`FitVocalNotesToLyrics`), atalho na barra do karaokê, ferramenta de revisão com Desfazer/Refazer e opção na simplificação da partitura (`LeadSheetSimplifier` com `MonophonicFitLyrics`).
- **Estabilização estrutural (Etapas 3, 5 e 6):** contrato formal e telemetria por operação (`KaraokeOperationTracker`), `LyricsRevision` semântico desacoplado de metadados de execução com retrocompatibilidade (`MatchesLyricsRevision`), alinhamento Viterbi CTC janelado por âncoras e subdivisão recursiva em `transcribe_lyrics.py`, seleção manual explícita da faixa vocal (`KaraokeVocalTrackBox`), otimização do gráfico vocal de 33 ms com dirty-checking e object pooling, compactação preventiva de histórico (64/128 MiB), GC conservador de áudios órfãos do workspace (`PruneUnreferencedAudio`), verificação prévia de espaço livre na importação de pacotes e placar vocal vinculado a cada nova amostra acústica (`VocalScoringSession.RecordSample` e `LiveVocalMonitor.GetFreshSample`).
- **Escopo restante (Etapa 7):** a homologação de precisão musical em corpus real anotado e a calibração acústica com microfones físicos/Bluetooth permanecem como etapa externa de validação de campo.

As execuções locais dos motores e os critérios restantes de campo e distribuição estão no [registro de homologação da etapa 7](HOMOLOGACAO-ETAPA-7.md).
