# Andamento e compasso

O domínio C# calcula BPM por intervalo entre batidas e preserva os timestamps
detectados. A estimativa corrige intervalos isolados compatíveis com uma batida
perdida ou adicional e suaviza o ruído por mediana. Um salto precisa superar 6 BPM
e 6% e aparecer nas janelas antes e depois da fronteira. Rampas sustentadas são
classificadas pela inclinação e os trechos irregulares podem ficar como `Variable`.

A inferência requer dois compassos completos consecutivos com a mesma hipótese.
Um compasso incompleto ou isolado fica indeterminado. Três ou quatro pulsos
sustentam as hipóteses 3/4 e 4/4. Para 6/8, o analisador exige dois pulsos e evidência
independente de subdivisão ternária. Quando há compassos de dois pulsos, o worker
SciPy extrai onsets do WAV canônico e armazena os timestamps em cache. O C#
procura onsets perto de 1/3 e 2/3 dos dois pulsos e verifica se também há um
ataque conflitante no meio do pulso. Sem evidência suficiente, o compasso fica
indeterminado. Se o worker opcional falhar, a aba Ritmo exibe um aviso e a
análise de batidas e andamento continua.

O contrato JSON de análise rítmica emite a versão 2 e lê a versão 1. Na versão 2,
a confiança por batida e a unidade de pulso podem ficar nulas. Nesses casos, o BPM
representa a frequência dos pulsos detectados, sem assumir que cada pulso é uma semínima.

## Validação sem abrir a janela

Com o [ambiente da etapa anterior](04-BATIDAS-BEAT-THIS.md) configurado, rode no PowerShell:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --analyze-rhythm 'D:\Audio\ensaio.wav' 'D:\Modelos\final0.ckpt'
```

O comando normaliza o áudio, reaproveita as batidas em cache e imprime o JSON.
A suíte padrão usa sequências anotadas para verificar BPM e compasso sem carregar
pesos de IA.

## Análise pela janela do Tutor de Violão

Carregue um WAV ou um stem e abra a aba **Ritmo**. Escolha o checkpoint local do
Beat This! ou defina `MAESTRINI_BEAT_THIS_CHECKPOINT` com o caminho Windows
antes de abrir o Panda. Selecione **Áudio direto** ou **Percussão (HPSS)** e
clique em **Analisar ritmo**. O botão **Cancelar** na barra superior interrompe
a operação atual. A aba indica quando reaproveita as batidas do cache e limpa
os resultados ao trocar de áudio.

## Usar o mapa rítmico no MusicXML

1. Abra um WAV ou carregue um stem e rode **Analisar ritmo** na aba **Ritmo**.
2. Para o mesmo áudio, rode **Analisar** no modo **Completo** ou **Somente Transcrição**.
3. Na aba **Transcrição**, clique em **Exportar MusicXML**.

O exportador usa os compassos inferidos e converte o BPM pela unidade de pulso.
Rampas viram marcações discretas de andamento. Onde o ritmo está indeterminado,
a exportação usa a última indicação conhecida ou começa em 4/4 e 120 BPM.
Sem dados rítmicos aproveitáveis, vale a exportação anterior.

## Exportar a partitura em PDF

No mesmo fluxo da exportação MusicXML, clique em **Exportar Partitura (.pdf)**.
O PDF usa os mesmos compassos e a mesma conversão de BPM do MusicXML. Mostra a
fórmula de compasso no início de cada pauta e onde ela muda. Quando há várias
marcações de andamento no mesmo compasso, o PDF mostra a primeira e a última
como intervalo. A exportação padrão permanece disponível em 4/4 e 120 BPM
quando não há um mapa rítmico aproveitável.

## Ajustar o ritmo da exportação

Na aba **Ritmo**, preencha **BPM (semínima)**, **Compasso** ou ambos em **Na
exportação**. Os valores manuais valem para toda a partitura em MusicXML e PDF.
Campo em branco usa o mapa automático. Sem mapa, os valores padrão são 120 BPM
e 4/4. Em 6/8, se o andamento conhecido for de 100 pulsações de semínima
pontuada por minuto, informe 150 BPM no campo manual, que usa semínimas.

Os ajustes funcionam também com uma transcrição sem análise rítmica. Trocar
o WAV ou stem limpa os campos. Rodar novamente a análise rítmica do mesmo
arquivo preserva os valores que você digitou.

## Validar o worker de transientes

Com FFmpeg, SciPy e SoundFile no ambiente de áudio configurado, execute:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --ffmpeg --onsets
```

Esse teste usa WAVs anotados com batidas de referência e executa o worker
real para distinguir subdivisões binárias e ternárias. A validação do
compasso em gravações depende também das batidas e dos tempos fortes
detectados pelo Beat This!.

## Medir loudness e pico de amostra

Instale `pyloudnorm` na mesma venv WSL usada pela aba Ritmo:

```bash
"$HOME/.local/bin/uv" pip install --python "$HOME/AI-LAB/venvs/audio-rhythm/bin/python" pyloudnorm
```

Com um WAV ou stem aberto, use **Ritmo → Medir loudness**. O resultado usa o WAV
canônico estéreo e mostra LUFS integrado e o pico de amostra em dBFS. Silêncio ou
áudio abaixo do limiar de medição pode não ter LUFS. Um trecho com menos de
400 ms ainda pode ter pico. Pico de amostra é a maior amostra digital e não
mede os picos entre amostras. A medição funciona sem checkpoint do Beat This!.

Para executar o teste com FFmpeg e pyloudnorm reais:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --ffmpeg --loudness
```

## Segmentar mudanças graduais de andamento

Para habilitar a segmentação na análise de ritmo, instale Ruptures no ambiente
Python do worker:

```bash
"$HOME/.local/bin/uv" pip install --python "$HOME/AI-LAB/venvs/audio-rhythm/bin/python" ruptures
```

O Ruptures recebe apenas a curva de BPM e os timestamps, e sugere fronteiras
por ajuste linear. O C# valida as sugestões e mantém os saltos confirmados e
as mudanças de unidade de pulso. Curvas quase planas ou curtas são tratadas
diretamente pelo C#. Se o worker opcional falhar, a análise mantém a
estimativa local e mostra um aviso na aba **Ritmo**.

O teste abaixo executa o worker real com sequências de batidas anotadas,
sem carregar o Beat This!:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --tempo-changes
```

## Estrutura musical com MSAF

Instale o MSAF na venv de ritmo do WSL. A versão 0.1.84 foi exercitada em CPU
com Python 3.14:

```bash
"$HOME/.local/bin/uv" pip install --python "$HOME/AI-LAB/venvs/audio-rhythm/bin/python" msaf==0.1.84
```

Abra um WAV ou stem e use **Estrutura → Detectar seções**. O adaptador calcula
características espectrais em mono e usa o algoritmo Foote do MSAF para sugerir
fronteiras. O C# valida as fronteiras, ignora divisões que criariam fragmentos
menores que dois segundos e reaproveita resultados íntegros pelo cache.
O resultado lista intervalos numerados e agrupa seções com descritores espectrais
parecidos. Uma sequência A–B–A indica que a primeira e a terceira seções se
parecem pelo timbre. O C# compara uma seção com todos os membros do grupo e
atribui letras pela ordem de ocorrência. A quantidade de grupos depende do
áudio. As letras não classificam verso, refrão ou progressão harmônica.
O processo funciona sem checkpoint do Beat This!.

Para executar o worker real com o áudio sintético anotado:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --ffmpeg --structure
```

Para ouvir um trecho, selecione uma linha na aba **Estrutura** e clique em
**Ouvir seção**, ou dê duplo clique na linha. A reprodução usa o WAV ou stem
selecionado e para no fim daquela seção. Use **Parar seção** para interromper.
Ao trocar o áudio, a reprodução para e a lista anterior é limpa.

## Conferir as batidas com um guia de cliques

Na aba **Ritmo**, rode **Analisar ritmo** e clique em **Exportar guia de cliques**.
O Panda salva um WAV PCM mono de 44,1 kHz e 16 bits, com a duração da análise.
Cada clique acompanha o timestamp detectado e os tempos fortes recebem um
som mais agudo e mais forte. Abra o guia e a gravação como duas faixas alinhadas
no início para conferir o sincronismo. As correções manuais de BPM e compasso
se aplicam à partitura. O guia representa as batidas detectadas.

Para conferir o alinhamento no próprio Panda, use **Ritmo → Ouvir com
cliques** depois de analisar o WAV ou stem. A prévia mistura os cliques ao
áudio selecionado na taxa de amostragem dele. Use **Parar prévia** para
interromper. Trocar de áudio ou rodar outra análise invalida a prévia atual.

Para começar em outro ponto, ajuste **Início da prévia** antes de ouvir.
Durante a reprodução, **Volume dos cliques** muda apenas o nível dos cliques.
Em 0%, só a gravação é ouvida. Para trocar o ponto de início, pare a prévia,
ajuste a posição e volte a tocar.

Para estudar uma passagem em repetição, ajuste **Início da prévia**, marque
**Repetir trecho** e escolha o **Fim**. Clique em **Ouvir com cliques**. O
áudio e os cliques voltam juntos ao ponto de início até você clicar em
**Parar prévia**. O trecho deve ter pelo menos 0,1 segundo. Pare a prévia
antes de alterar os pontos de início e fim.

Para praticar uma seção detectada sem marcar os limites à mão, selecione-a
na aba **Estrutura** e clique em **Praticar com cliques**. O Tutor prepara o
ritmo se precisar, abre a aba **Ritmo** e inicia a repetição. Se houver uma
análise do mesmo áudio, ela é reaproveitada.

Use o seletor **Velocidade da prévia** para estudar a 85%, 75% ou 60%.
O FFmpeg prepara a versão desacelerada preservando a afinação. Os limites do
trecho continuam indicados em segundos da gravação original, e os cliques
acompanham a escala de tempo da prévia. O áudio preparado é cacheado por
velocidade. Esta configuração vale apenas para ouvir e praticar.

Para voltar aos mesmos pontos depois, digite um nome e use **Salvar ajuste
de estudo** na aba **Ritmo**. O Panda guarda início, fim, repetição, velocidade
e volume dos cliques para cada nome e conteúdo de WAV ou stem. Salvar com o
mesmo nome atualiza aquele ajuste. O ajuste único salvo pelas versões anteriores
aparece como **Padrão**.

Ao reabrir a gravação, analise o ritmo e clique em **Carregar ajuste de estudo**
para consultar a lista. Selecione o nome desejado e carregue. Uma cópia
idêntica do arquivo reaproveita os ajustes. O armazenamento fica em
`%LOCALAPPDATA%\MaestriniDev\MusicTutor\PracticePresets`.

Selecione um ajuste salvo na lista para **Renomear** ou **Excluir**. A
renomeação aceita alterar maiúsculas e minúsculas do mesmo nome. Se o nome
já pertencer a outro ajuste, o Panda preserva os dois. A exclusão pede
confirmação e remove apenas a configuração salva, mantendo os controles
atuais e o WAV ou stem.

Para guardar uma cópia dos ajustes, use **Exportar ajustes**. O JSON inclui
todos os ajustes salvos e o identificador do conteúdo do áudio. Para recuperar,
abra o mesmo WAV ou uma cópia idêntica e use **Importar ajustes**. Nomes
duplicados preservam os valores locais. A janela mostra a quantidade importada
e a quantidade já existente. A transferência funciona antes de analisar o ritmo.

Durante a prévia com cliques, use **Pausar prévia** e **Retomar prévia** para
continuar do mesmo ponto. A posição mostrada usa os segundos do áudio original,
inclusive em velocidade de estudo. Durante a repetição, o indicador volta ao
início do trecho junto com o áudio. **Parar prévia** encerra a sessão atual.

Para escolher um trecho pelo ouvido, toque ou pause a prévia e use **Marcar
início aqui** e **Marcar fim aqui**. Marcar o fim habilita **Repetir trecho**.
A prévia atual segue tocando como começou. Clique novamente em **Ouvir com
cliques** para usar os novos limites, ou salve o ajuste de estudo depois de
parar. As marcas usam o tempo original do áudio, mesmo em velocidade reduzida.

Marque **Contagem inicial (4)** para ouvir quatro pulsos antes de entrar junto
com o áudio. A contagem usa as batidas próximas ao ponto de início e acompanha
a velocidade da prévia. Se houver poucos dados, usa 120 BPM na velocidade
original como referência. Ela toca uma vez ao iniciar e o áudio segue
repetindo sem nova contagem. O nível acompanha **Volume dos cliques**.

Na aba **Ritmo**, use **Exportar relatório JSON** depois de concluir pelo
menos uma análise do WAV ou stem selecionado. O arquivo reúne os resultados
disponíveis de batidas, andamento, compasso, seções e loudness. Os tempos
usam segundos do áudio original. O relatório inclui o nome do arquivo de
áudio e a versão do formato. Ao trocar de WAV ou stem, faça novas análises
para habilitar a exportação.

Na aba **Estrutura**, use **Exportar marcadores do Audacity** para salvar
todas as seções detectadas em um arquivo TXT. Cada marcador usa o início e
o fim em segundos do áudio original e inclui o grupo quando identificado.
No Audacity, abra o mesmo WAV ou stem e importe o TXT em **Arquivo →
Importar → Rótulos**. As regiões aparecem em uma faixa de rótulos.

Na aba **Estrutura**, selecione uma seção com grupo e use **Anterior do
grupo** ou **Próxima do grupo** para percorrer suas ocorrências na ordem
do áudio. A navegação muda a seleção. Use **Ouvir seção** ou **Praticar
com cliques** quando quiser iniciar a reprodução do trecho selecionado.

Use **Preparar loop** para levar a seção selecionada à aba **Ritmo**
com a repetição ativada. Se precisar, o Guitar Tutor analisa as batidas
primeiro. Ajuste a velocidade, o volume dos cliques e a contagem inicial
antes de clicar em **Ouvir com cliques**. **Praticar com cliques** continua
disponível para iniciar a reprodução logo após preparar o trecho.

**Salvar** guarda também o estado de **Contagem inicial (4)** junto
com os demais ajustes de estudo, inclusive nos backups. Ao carregar
um ajuste antigo, a contagem fica desativada.

Use **Listar ajustes** na aba **Ritmo** para consultar os nomes salvos
para o áudio selecionado, inclusive antes de analisar as batidas. Depois
da análise, selecione o nome e clique em **Carregar ajuste de estudo**
para aplicar os valores à prévia.

## Validação local com um WAV real

Depois de configurar o Beat This!, MSAF, pyloudnorm e FFmpeg no WSL,
rode na raiz do Panda pelo PowerShell. Informe um WAV com batidas claras
e o mesmo checkpoint local que você usa no Guitar Tutor.

```powershell
$wav = Read-Host 'Caminho absoluto do WAV'
$checkpoint = Read-Host 'Caminho absoluto do checkpoint .ckpt'
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --smoke-study $wav $checkpoint
```

O teste chama os workers reais e verifica se os resultados formam uma seção
utilizável, se o loop sobrevive ao backup e à restauração e se as exportações
JSON, Audacity e WAV são legíveis. Os arquivos gerados e o cache do teste
ficam numa pasta temporária removida ao terminar. Avisos de segmentação
opcional aparecem no console. Uma falha obrigatória retorna código 1.
A última linha mostra o total de verificações aprovadas nesse modo.

Para validar também a interface e a saída de áudio no Windows, abra o mesmo
WAV no Guitar Tutor. Em **Estrutura**, detecte as seções. Se houver grupos
repetidos, percorra-os com os botões de grupo. Use **Preparar loop** e confirme
que os limites aparecem na aba **Ritmo** antes da reprodução. Ligue a contagem
inicial, use **Ouvir com cliques** e salve o ajuste depois de parar. Troque os
valores, carregue o ajuste salvo e confira se a contagem e os limites voltaram.
Finalize com `.\Tests\Run-Validation.ps1 -Configuration Release`.
