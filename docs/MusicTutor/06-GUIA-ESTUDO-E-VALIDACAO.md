# Guitar Tutor no Windows e WSL

O Panda executa a interface, os ajustes e as exportações no Windows. O WSL
executa os workers de áudio em CPU. Abra um WAV local ou selecione um stem
para analisar e estudar. Mantenha o WAV e o checkpoint em unidades acessíveis
pelo WSL.

## Configuração inicial

- Use o SDK .NET 10 e o Node.js com npm para compilar o Panda.
- Configure o [Beat This! e o checkpoint local](04-BATIDAS-BEAT-THIS.md).
  A aba **Ritmo** mostra o arquivo ativo. **Verificar checkpoint** testa o
  carregamento real do modelo no ambiente configurado.
- Configure o [FFmpeg e os workers de áudio](05-ANDAMENTO-E-COMPASSO.md)
  para seções com MSAF, loudness com pyloudnorm, transientes com SciPy e
  mudanças de andamento com Ruptures.

## Sessão de estudo

1. Abra o WAV ou selecione um stem no **Tutor de Violão**.
2. Em **Estrutura**, use **Detectar seções**. Se uma seção tiver outras
   ocorrências do mesmo grupo, percorra-as com **Anterior do grupo** e
   **Próxima do grupo**.
3. Selecione a seção e use **Preparar loop**. Na aba **Ritmo**, confira os
   limites, escolha a velocidade e ajuste o volume dos cliques. Ative
   **Contagem inicial (4)** se quiser quatro pulsos antes de tocar.
4. Use **Ouvir com cliques**. Depois de parar, dê um nome ao perfil e clique em
   **Salvar ajuste de estudo**. **Listar ajustes** consulta os nomes; **Carregar
   ajuste de estudo** aplica o perfil escolhido após a análise rítmica.
5. Use **Exportar ajustes** para guardar perfis em um backup JSON. Para
   recuperar os perfis, selecione um WAV com o mesmo conteúdo e use
   **Importar ajustes**. Nomes já existentes preservam os valores locais.

### Arquivos de saída

| Controle | Saída |
| --- | --- |
| **Exportar ajustes** | Backup dos perfis de estudo para importar no Panda |
| **Exportar relatório JSON** | Resultados concluídos de ritmo, estrutura e loudness para o áudio selecionado |
| **Exportar marcadores do Audacity** | TXT com os intervalos das seções. Importe em **Arquivo → Importar → Rótulos** no Audacity |
| **Exportar guia de cliques** | WAV com os cliques gerados a partir das batidas detectadas |

## Validação

Na raiz do Panda, execute no PowerShell a suíte integrada. Ela mostra as
verificações aprovadas por projeto e encerra com o total.

```powershell
.\Tests\Run-Validation.ps1 -Configuration Release
```

Use também a [validação com WAV e checkpoint reais](05-ANDAMENTO-E-COMPASSO.md#validação-local-com-um-wav-real)
para exercitar os workers do seu ambiente. O teste trabalha em uma pasta
temporária. Para conferir reprodução e saída de áudio, use o mesmo WAV em uma
sessão de estudo na interface.

Se o teste falhar ao carregar o checkpoint, confira primeiro a distribuição,
o usuário WSL e o Python configurado. Se a mensagem indicar um módulo ausente,
instale a dependência no Python que o Panda realmente usa. Para revisar um
ajuste que aparece vazio, selecione o WAV original ou uma cópia de conteúdo
idêntico e consulte novamente com **Listar ajustes**.

Quando o Beat This! identifica um módulo ou pacote ausente, o diagnóstico mostra seu
nome. Se o WSL falhar ao iniciar o interpretador, confira se o executável
configurado em `MAESTRINI_BEAT_THIS_PYTHON` existe para o usuário e a
distribuição usados pelo Panda. Depois do ajuste, use **Verificar checkpoint**
para confirmar que o modelo carrega.

A análise de seções (MSAF), a medição de loudness, a detecção de
transientes e a segmentação de andamento usam o mesmo diagnóstico do
ambiente Python. Falhas dos workers auxiliares de transientes e andamento
aparecem como avisos quando o mapa de ritmo ainda pode ser calculado.

Quando a preparação de áudio falhar, o Panda mostra o diagnóstico do
FFmpeg. Se o WSL indicar que o executável está ausente, confira se
`ffmpeg -version` funciona na distribuição e no usuário configurados no
Panda. Se o erro for de leitura do áudio, confira o WAV ou exporte uma nova
cópia a partir da origem.

Em **Ritmo**, use **Verificar ambiente** antes de analisar um WAV. O Panda
consulta FFmpeg, Beat This! no modo de entrada selecionado, MSAF, pyloudnorm,
SciPy e Ruptures. Cada resultado aparece separadamente e você pode interromper
a consulta com **Cancelar**. Para confirmar o carregamento do modelo, use
também **Verificar checkpoint**.

### Verificar ambiente pelo PowerShell

Use o mesmo diagnóstico da aba **Ritmo** antes de abrir o Panda:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --check-environment
```

O modo padrão é áudio direto. Acrescente `hpss` após `--check-environment`
para incluir as dependências específicas do modo percussivo. O comando
mostra o resultado por worker e o total de verificações aprovadas na última
linha. O código de saída é 0 se todos passarem, 1 em caso de falha e 130
quando a verificação é cancelada com Ctrl+C.

Para testar também o carregamento dos pesos em CPU, acrescente
`--checkpoint <arquivo.ckpt>`. Use o caminho explícito do arquivo local.

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --check-environment hpss --checkpoint 'D:\Modelos\final0.ckpt'
```

O checkpoint aparece como uma verificação adicional no relatório. O código
de saída indica falha se os pesos não puderem ser carregados.

Para copiar o diagnóstico na interface, clique no resultado da aba **Ritmo**
e use **Ctrl+A**, seguido de **Ctrl+C**.

Acrescente `--json <relatório.json>` ao final do comando para guardar um
relatório estruturado, inclusive se algum componente falhar. Use um caminho
novo em uma pasta que já exista. Um relatório existente é preservado, e o
total continua na última linha do console.

Para incluir o diagnóstico na validação geral do Panda, use:

```powershell
.\Tests\Run-Validation.ps1 -Configuration Release -CheckMusicEnvironment -MusicMode hpss -MusicCheckpoint 'D:\Modelos\final0.ckpt'
```

`-MusicCheckpoint` e `-MusicEnvironmentJson` são opcionais. As verificações
do ambiente aparecem em uma linha separada no resumo, entram no total
final e propagam falha ao PowerShell quando alguma dependência está ausente.

## Transcrever piano

Abra um WAV ou selecione o stem `piano` gerado pelo Demucs de seis faixas.
No seletor de modo, escolha **Transcrição (Piano)** e clique em **Analisar**.
O Panda executa `analyze_piano.py` em CPU e abre a aba **Transcrição**.
**Transcrição (Basic Pitch)** continua disponível no mesmo seletor.

Se `piano_transcription_inference` estiver em outra venv, aponte o Panda
para ela no PowerShell antes de abrir o aplicativo. Os caminhos abaixo
são exemplos e devem existir dentro do WSL.

```powershell
$env:MAESTRINI_PIANO_PYTHON = '/home/mestrinari/AI-LAB/venvs/audio-piano/bin/python'
$env:MAESTRINI_PIANO_CHECKPOINT_WSL = '/mnt/d/Modelos/piano.pth'
dotnet run --project '.\Maestrini Dev.csproj'
```

Sem essas variáveis, o piano usa o Python de `MAESTRINI_AUDIO_FAST_PYTHON`
e procura os pesos em
`~/piano_transcription_inference_data/note_F1=0.9677_pedal_F1=0.9186.pth`.
O fluxo usa pesos locais e respeita o cancelamento do Panda.

Na aba **Transcrição**, **Exportar JSON** inclui os tempos das notas, a
velocidade MIDI e os eventos de pedal. **Exportar MusicXML** e **Exportar
Partitura** usam a notação de pauta única e a quantização de notas do
gerador atual. Os dados de pedal ficam disponíveis no JSON.

### Editar notas e configurar a partitura

Na aba **Transcrição**, edite início e fim em segundos, número da nota MIDI,
amplitude e velocidade MIDI na tabela. Use **Adicionar nota** ou selecione
linhas e clique em **Remover selecionadas**. Aceita vírgula ou ponto decimal.
**Aplicar edições** atualiza o resumo durante a sessão. As três exportações
usam os valores atuais da tabela e sinalizam a primeira linha inválida.

Em **Configuração da partitura PDF**, informe título, autor e instrumento e
escolha se quer exibir acordes. Os campos vazios usam o cabeçalho padrão ou
omitem o autor. O BPM e o compasso manuais ficam na aba **Ritmo**. Exporte
novamente para gerar outro PDF com os novos ajustes.

### Edição da partitura

- **Desfazer** recupera as últimas 20 edições da tabela, incluindo adição e
  remoção de notas. Uma nova transcrição inicia outro histórico.
- Na tabela, **Voz** aceita de 1 a 16 e **Pauta**, 1 ou 2. Em **Figura**,
  use nomes como semínima, colcheia ou semicolcheia. Em **Haste**, informe
  cima, baixo ou sem. Campos vazios usam a notação automática. A figura
  muda a representação gráfica. Os tempos da nota definem sua duração.
- **Sistema** inicia uma nova linha no compasso que contém a primeira nota
  com aquele número. As quebras ocorrem entre compassos.
- Na configuração do PDF, **Início (s)** seleciona de onde sai a partitura.
  Uma nota sustentada que cruza esse ponto é recortada. Ajuste também os
  compassos por sistema e os sistemas por página. Com duas pautas, o PDF
  comporta até três sistemas por página. A **Prévia da partitura** fica ao
  lado da tabela e atualiza após uma breve pausa na digitação. O card usa
  o Microsoft Edge WebView2 Runtime para mostrar o mesmo PDF da exportação.
- Na aba **MusicXML**, use **Gerar da tabela**, edite o texto, valide e use
  **Exportar XML editado**. A validação verifica a sintaxe XML e a estrutura
  básica da partitura. O PDF continua usando a tabela como fonte.

Informe a **Quantidade de vozes** no topo, de 1 a 16. Uma linha sem voz
usa a voz 1. **Adicionar nota** insere acima da seleção e copia o intervalo
de início e fim. **Adicionar pausa** faz o mesmo e procura uma voz livre
na pauta selecionada. Se todas estiverem ocupadas, edite o intervalo ou a
voz da pausa. A exportação sinaliza pausas que se sobrepõem a notas ou
outras pausas da mesma voz e pauta.

Na coluna **Figura**, escolha uma figura no seletor, da semibreve à semifusa.
O início da nota ou pausa fica no mesmo ponto e o fim é recalculado pelo
andamento da partitura. O BPM manual da aba **Ritmo** tem prioridade sobre
o mapa detectado. Sem andamento disponível, o Panda usa 120 BPM.
**Automática** deixa o intervalo atual como está. **Desfazer** recupera a
figura e o fim anteriores.

### Preparar a transcrição

Escolha a **Quantização** antes de clicar em **Analisar**. As opções vão de
1/1 a 1/64. O Panda ajusta início e fim das notas à grade musical ao receber
a transcrição. O BPM manual tem prioridade, seguido pelo andamento detectado
e por 120 BPM. A opção **Desativada** mantém os tempos do modelo. Os eventos
de pedal mantêm os tempos originais.

Em **Total de sistemas**, informe quantas linhas de partitura deseja na
distribuição inicial. A prévia, o PDF e o MusicXML repartem os compassos entre
as linhas e preservam as quebras manuais. O número efetivo é limitado pelos
compassos existentes e pelo máximo de oito compassos por sistema. Deixe o
campo vazio para usar a distribuição anterior.

### Ritmo antes da transcrição de piano

**Transcrição (Piano)** analisa primeiro o mesmo WAV ou stem com o Beat This!
e o modo **Áudio direto** ou **HPSS** selecionado na aba Ritmo. Escolha um
checkpoint local do Beat This! quando solicitado. Depois, o modelo de piano
recebe o áudio e estima notas e pedal. O Panda usa as batidas, tempos fortes,
andamento e compasso para montar a partitura. O primeiro tempo forte alinha
a grade e pode marcar a anacruse. A grade musical é aplicada às
notas depois da inferência, pois o modelo de piano recebe apenas o áudio.

**Auto · piano 1/16** usa a grade de semicolcheias quando há andamento
utilizável. **Desativada** mantém os tempos das notas do modelo e ainda usa
o mapa na partitura. A exportação JSON do piano inclui o mapa rítmico.
Se a primeira etapa falhar, dê atenção ao diagnóstico do Beat This! antes
de tentar transcrever. Se o worker concluir sem andamento utilizável, o
Panda sinaliza o caso e preserva os tempos no modo automático.

Você também pode mudar **Quantização** depois de transcrever. A prévia,
o PDF e o MusicXML gerado da tabela aplicam a grade selecionada a uma cópia
das notas e pausas editadas. A tabela e a exportação JSON mantêm os tempos
editados. Se a grade criar sobreposição de pausa na mesma voz e pauta,
escolha uma grade mais fina ou ajuste o intervalo.

Para editar figuras em lote, selecione linhas com **Ctrl+clique** ou um
intervalo com **Shift+clique**. Use **Selecionar todas** para abranger a
tabela inteira. Escolha **Figura das selecionadas** e clique em **Aplicar à
seleção**. **Desfazer** restaura o lote em uma ação. Se uma linha ultrapassar
o fim do áudio, o Panda informa a linha e mantém o lote intacto.

Para piano, **Piano em duas pautas automáticas** distribui as notas
por altura na prévia, PDF e MusicXML gerado da tabela. Até Mi4 vai
para a pauta inferior e acima de Mi4 vai para a superior, preservando
pausas, vozes e pautas manuais mesmo em trechos exclusivamente graves.
Pedais de sustentação (`CC64`), cifras completas com baixos invertidos,
armadura de clave e pausas automáticas de compasso parcial são refletidos
no MusicXML e no PDF, com reaproveitamento automático em cache das etapas
de IA para o mesmo WAV. Desmarque o controle para escolher todas as
pautas manualmente na tabela.

## Parâmetros das IAs, Fusão de Análises e Base RAG por Música

Na aba **Ritmo**, o campo **Pulsos/compasso** pode ficar vazio para manter a
inferência automática. Informe um valor de 2 a 12 para fixar a quantidade de
pulsos usada na identificação do compasso, por exemplo `4` para 4/4 ou `6`
para 6/8. O valor entra na identidade do cache e fica salvo no perfil e na
execução registrada.

- **Parâmetros do Motor IA:** Cada aba (`Afinador`, `Acordes & Harmonia`,
  `Ritmo`, `Estrutura`, `Transcrição`, `Stems`) possui um painel retrátil com
  os parâmetros do respectivo motor e descrições em `ToolTip`, além do seletor
  de perfis e da aba **Laboratório IA & Fusão** com o catálogo completo.
- **Fusão de Execuções (`Runs`):** Cada execução salva parâmetros e métricas na
  música correspondente; na aba **Laboratório IA & Fusão** é possível combinar
  afinação, harmonia, transcrição, ritmo, estrutura e loudness de execuções
  diferentes na partitura e na base de conhecimento.
- **Base de Conhecimento & Modal RAG:** A base isola chunks semânticos por
  música (ficha técnica, seções MSAF, janelas de 4 compassos com overlap, diffs
  entre experimentos e anotações do músico), suporta embeddings locais via
  Ollama (`/api/embed`) com busca híbrida BM25 + vetorial e pode ser auditada
  no modal **Base de Conhecimento (RAG)…** ou consultada na aba **Tutor Panda**.
  Ao concluir uma análise de ritmo, estrutura, loudness ou música, o Panda
  registra automaticamente uma execução e reconstrói os chunks. Para gerar a
  representação vetorial, abra **Base de Conhecimento (RAG)…**, selecione a
  música e use **Indexar embeddings**. O botão **Reindexar Chunks** refaz os
  trechos depois de trocar a composição das execuções.

### Separação de instrumentos com Demucs

Use o segmento automático ou informe um número inteiro de **5 a 7 s**
para os modelos HTDemucs disponíveis. O Panda identifica o worker, as
versões do ambiente e os pesos locais antes de consultar o cache. Os
pesos precisam existir em `hub/checkpoints` dentro de
`MAESTRINI_DEMUCS_CACHE_WSL` (o diretório usado como `TORCH_HOME`).

Cada separação concluída tem uma pasta própria em
`%LOCALAPPDATA%\MaestriniDev\MusicTutor\Stems`. As faixas só aparecem
depois que o Panda valida os WAVs esperados. Um cache de separação já
válido pode ser reaproveitado se a entrada, o ambiente e os ajustes
coincidirem e os WAVs estiverem íntegros.

Se os pesos não estiverem no cache configurado, o worker verifica também
`checkpoints` diretamente nesse diretório e o cache padrão do PyTorch no
WSL (`$XDG_CACHE_HOME/torch/hub/checkpoints` ou
`~/.cache/torch/hub/checkpoints`). O cache configurado tem prioridade.
Cada modelo precisa do seu próprio arquivo de pesos.

Em **Stems (Demucs)**, separe com **6 Stems** e use **Separar guitarra
por lado**. O Panda mantém o stem `guitar` e gera duas candidatas mono
com o mesmo tempo do original, uma por canal. Use **Ouvir Stem** e
**Analisar Stem Selecionado** normalmente. O recurso funciona melhor
quando as guitarras ocupam lados diferentes da gravação. Um stem mono
ou praticamente idêntico nos dois lados gera um diagnóstico.

Em **Parâmetros do Motor IA (Demucs)**, os botões **Rápido**, **Padrão** e
**Detalhado** preenchem shifts, overlap e segmento. Você pode editar os valores
antes de **Separar Instrumentos**. Teste o Detalhado primeiro em trechos curtos.

Em **Ajustes da guitarra por lado**, **Canais originais** mantém a separação
por canal. **Por dominância** reduz gradualmente o lado mais fraco quando a
diferença de energia passa do limiar. Para guitarra com reverb ou delay, comece
com **3 dB** de dominância, **6 dB** de redução e **120 ms** de janela e compare
com os canais originais. Redução menor preserva mais ambiência. Os ajustes
aparecem no nome das candidatas, permitindo compará-las na mesma lista.
Efeitos espalhados pelos dois canais e guitarras no mesmo lado continuam
difíceis de isolar com informações estéreo.
