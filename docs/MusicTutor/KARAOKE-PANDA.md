# Karaokê Panda independente

O karaokê pode ser aberto diretamente pelo item **Karaokê Panda** no menu de botão direito do Panda e pela face **ANÁLISE** do cubo de IA de Música. O menu do cubo também oferece o mesmo acesso.

A janela de reprodução também abre ao abrir um .panda pelo Windows. Use **Abrir .panda…** ou arraste o pacote para a janela e clique em **Reproduzir**. O player usa a mixagem salva, acompanha a letra por palavra ou sílaba e mostra as curiosidades disponíveis no pacote.

Em **Fila**, use **Adicionar .panda…** para selecionar várias músicas. Use **Subir**, **Descer** e **Remover** para organizar a espera. **Tocar agora** abre o item selecionado, e **Próxima** avança para o primeiro item. A fila avança automaticamente no fim natural da música. Um pacote inválido é pulado com o motivo exibido na tela. A fila existe enquanto o player estiver aberto.

O menu **Abrir na mesa de edição** abre uma aba com o pacote atual. Os comandos de karaokê na mesa ficam em **Arquivo**, **Analisar**, **Revisar** e **Exportar**. **Revisar → Partitura vocal / cifra…** abre as duas prévias. Se acordes revisados se sobrepuserem, a notação limita a duração exibida à entrada seguinte e conserva os tempos originais da revisão.

### Letra interativa e partitura

No player, o scroll avança continuamente entre as frases conforme o áudio. As linhas mantêm o tamanho e a posição ao trocar o destaque, com uma transição de opacidade. A letra e as curiosidades quebram a linha na pontuação final. A faixa abaixo do texto mostra o avanço da frase atual. A barra logo abaixo mostra a posição da música e permite buscar outro trecho. Clique numa frase ou selecione-a com Tab e pressione Enter para saltar para aquele trecho. Ative **Acordes** para ver as cifras junto do texto e o acorde que está tocando, segundo os tempos salvos no pacote.

- **Analisar → Análise para partitura…** mantém o fluxo de notas, acordes, ritmo e revisão para montar a pauta e a cifra.
- **Analisar → Sincronizar letra do player por áudio…** usa o rascunho ou o texto da letra atual e sincroniza palavras e sílabas diretamente com a faixa vocal. O resultado é independente da grade, das notas revisadas e dos tempos da partitura.
- **Analisar → Importar letra silábica do player (JSON)…** permite incorporar uma letra já alinhada. Ao salvar o .panda, ela é gravada em `letra.player.karaoke.json` e passa a ser a letra prioritária do player. Ela usa o tempo da fonte vocal ou o tempo da mixagem quando o pacote não indica uma faixa de voz.
- **Menu → Carregar letra silábica (JSON)…**, no player, troca a letra só para a reprodução atual. Pacotes anteriores continuam usando sua letra sincronizada já existente.

## Sessões em abas e entrada de áudio

A mesa organiza cada sessão em uma aba com mixer, posição, letra, análises e alterações independentes. **Nova sessão** abre uma aba vazia. **Abrir WAV / Panda em nova aba…** aceita WAV, .panda, .zip e .pandamix. O WAV começa com uma única trilha e os ajustes padrão. Abrir a mesa novamente pelo Tutor acrescenta uma aba à janela existente.

**Importar trilha…** adiciona um ou mais WAVs à aba ativa, preservando os ajustes aplicados, a letra, o rascunho e o vínculo com o pacote aberto. A análise de acordes fica desatualizada após mudar a composição da mixagem. Salvar o .panda inclui as trilhas adicionadas; uma mesa sem letra pode ser salva pelo botão **Salvar sessão…**.

O campo **Link** e **Baixar e separar** encadeiam o download WAV existente (yt-dlp/ffmpeg no WSL) e a separação Demucs no modelo selecionado. Com **Analisar tudo após separar** marcado, a nova aba executa letra, sílabas do player, voz, harmonia, instrumentos, estrutura e Maestro. A tela deixa revisar o andamento, cancelar ou salvar o pacote. **Analisar tudo…** abre o mesmo fluxo para a aba atual. **Separar WAV…** usa um arquivo local e abre os instrumentos em outra aba. Há indicação da etapa e um botão **Cancelar**. Falha ou cancelamento não substitui a sessão atual. Os áudios permanecem em `%LOCALAPPDATA%/Panda/Karaoke/Downloads` ou `Separacoes` para que sessões salvas continuem encontrando as fontes.

**Fila de downloads…** recebe um link por linha e pede a pasta de destino uma vez. A fila baixa e separa cada faixa, pode rodar **Analisar tudo**, salva `Nome da música-panda.panda` e segue. **Salvar também o áudio original em MP3** grava `Nome da música.mp3` ao lado do pacote. Os WAVs internos continuam disponíveis para os motores e para a mesa. Nomes repetidos recebem sufixos. O status informa falhas por item, e **Cancelar** interrompe a fila preservando as saídas já salvas.


Os modelos disponíveis são `htdemucs_6s` (seis instrumentos), `htdemucs` e `htdemucs_ft` (voz, bateria, baixo e outros). O `ft` executa um conjunto de quatro modelos e pode demorar mais; não oferece piano e guitarra separados. O worker reconhece checkpoints legados `.th` e os modelos oficiais Safetensors já no cache Hugging Face, incluindo todos os pesos do conjunto na identidade do cache. A separação usa os arquivos locais; os pesos do `htdemucs_ft` foram preparados neste ambiente.

Ao trocar de aba, a reprodução e o microfone da aba anterior são parados. **Ctrl+S** atua na aba ativa. As abas adicionais podem ser fechadas pelo ×, com confirmação se houver alterações. Fechar a janela aguarda o cancelamento das operações e libera todas as sessões.

## Recuperação automática das abas

A mesa salva uma recuperação a cada 15 segundos e antes de fechar a janela. Na próxima abertura do Panda, restaura as abas, a seleção, os ajustes aplicados da mixagem, loops, posição, letra sincronizada, rascunho, Maestro, acordes, notas vocais e parâmetros de detecção. A reprodução e o microfone começam parados.

Os arquivos ficam em `%LOCALAPPDATA%/Panda/Karaoke/Workspace`. Os áudios são copiados e identificados pelo conteúdo, evitando duplicar arquivos iguais entre abas e permitindo restaurar mesmo após mover o WAV original. Cada áudio possui sua pasta para isolar os arquivos auxiliares de fontes diferentes. A gravação do manifesto é atômica e mantém uma versão anterior para recuperar um manifesto interrompido. Uma falha ao salvar no fechamento mantém a janela aberta e informa o erro.

A recuperação preserva alterações ainda não exportadas e o vínculo com o `.panda` original. Ela não sobrescreve esse pacote: use **Salvar alterações** para atualizá-lo. Abas fechadas pelo × deixam de fazer parte da próxima recuperação. O limite é de 64 abas.

## Precisão e correções manuais

**Precisão dos motores…** permite escolher Chordino ou BTC, ajustar a duração mínima e a união dos acordes; para a voz, SwiftF0 ou PESTO, confiança mínima, resolução temporal e faixa de frequências. As opções são enviadas aos motores e preservadas na sessão e no `.panda`. A **Avaliação do canto** controla a tolerância do placar, separadamente da extração de notas. Filtros mais fortes podem ocultar eventos curtos ou suaves; resolução menor não garante maior acerto.

Em **Analisar → Precisão dos motores…**, o seletor de presets oferece **Voz equilibrada**, **Voz grave (50–420 Hz)**, **Voz aguda (140–1600 Hz)**, **Canto rápido e trocas de acorde**, **Voz suave e sustentada** e **Harmonia detalhada (BTC)**. Os valores podem ser ajustados antes de aplicar. Execute novamente a análise de voz ou de acordes para usar os novos parâmetros.

- **Oitavas.** A correção automática trata saltos breves e sequências de até 550 ms quando o contorno retorna à altura anterior e há apoio do segundo motor ou confiança menor no trecho duvidoso. Na revisão, selecione as notas e use **−1 oitava**, **+1 oitava** ou **Alt+↓/↑**. O ajuste conserva os tempos e vínculos da letra e pode ser desfeito. O segundo motor, quando ligado, também preenche janelas em que o principal ficou sem detecção, com custo adicional de inferência.
- **Sincronização.** A janela de encaixe define até onde procurar uma nota próxima para a palavra ou sílaba. O deslocamento de acordes da mixagem pode antecipar ou atrasar as entradas em até 500 ms em uma nova análise. A escolha de vocabulário do BTC controla o conjunto de acordes que o motor procura.
- **Cobertura da letra.** O modo de melodia única pode repartir uma nota sustentada entre sílabas e conservar várias alturas em um melisma. A revisão informa quantas palavras ficaram sem nota vinculada. A pauta informa quantas palavras ainda não têm nota aprovada. Esses casos pedem conferência no áudio e correção na revisão.

O PESTO roda em blocos de cerca de 30 segundos com margem de contexto e remonta os tempos em relação ao início do WAV. Em uma amostra local de fala de 110,60 s, com o mesmo passo de 25 ms, as duas versões produziram 1.846 quadros com os mesmos tempos e frequências no JSON. Nesta execução, o tempo total do worker passou de 6,38 s para 4,10 s e o pico de memória de cerca de 1.035 MiB para 604 MiB. A avaliação de acerto em canto continua dependendo de material anotado.

**Corrigir acordes / notas…** abre os eventos da harmonia da mixagem. **Revisar voz / sílabas…** abre a revisão vocal, e **Revisar eventos…** em cada card abre sua trilha. O editor permite aplicar a revisão e mudar de trilha, mantendo os rascunhos isolados até a aplicação.

Há abas de eventos e vínculos, originais/referências e JSON. Use **Aplicar revisão** para atualizar a sessão. As correções entram na recuperação e na exportação `.panda`. Reanálises preservam os originais e as revisões aplicadas; a proposta nova pode ser adotada no editor. O áudio fornecido pelo usuário permanece como fonte.

## Letra e análises lado a lado

A biblioteca permanece à esquerda. Ao lado dela, a letra e a coluna de análises têm uma divisória que pode ser arrastada para ajustar suas larguras. A biblioteca também tem sua própria divisória de largura.

A coluna da direita contém dois cards: **Maestro**, com os quatro tópicos e fontes, e **Acordes analisados**, com tonalidade estimada, motor de análise e eventos de acordes com seus tempos. Uma divisória horizontal permite redistribuir a altura entre os dois cards; ambos têm rolagem própria.

Os cards usam os resultados já presentes na música. Quando não há dados, exibem uma indicação dessa ausência. Ao trocar de pacote, os resultados anteriores são substituídos ou limpos, sem iniciar uma nova análise automaticamente.

## Ícone de arquivos .panda

O ícone usa a arte original `assets/Cantando.png`, convertida para `assets/Cantando.ico` nos tamanhos 16, 24, 32, 48, 64, 128 e 256 pixels. A conversão preserva proporção e transparência. O instalador e o registro automático na inicialização apontam para esse ICO, que também é usado pela janela independente do karaokê.

Para gerar o ICO novamente após atualizar o PNG, execute `Tools/Icons/Convert-KaraokeIcon.ps1` em PowerShell STA. O ICO gerado acompanha as saídas de compilação e publicação; o PNG original permanece como fonte da arte.

## Salvar alterações

Depois de importar um pacote, **Salvar alterações** ou **Ctrl+S** atualiza o próprio arquivo aberto. O título da janela mostra o nome do pacote e um asterisco quando há mudanças registradas.

O pacote inclui os áudios e os ajustes aplicados das faixas/master, sincronia, loop, configurações de exportação, letra sincronizada, notas da voz quando disponíveis, resumo do Maestro, contexto musical e fichas/fontes vinculadas.

Se a letra do editor foi modificada e ainda não foi realinhada, ela é salva como rascunho em `lyrics.draft.txt`. Ao reabrir, o editor restaura o rascunho e orienta o realinhamento. A letra sincronizada anterior continua válida até que o usuário realinhe o texto. Cortes digitados nas linhas da mesa precisam ser aplicados pelo controle existente antes de salvar.

Sem pacote aberto, o botão oferece salvar um novo .panda. Exportar para outro nome cria uma cópia e mantém a identidade do pacote original aberto. Se houver edições durante o salvamento, o asterisco permanece para indicar mudanças posteriores ao conteúdo salvo.

O arquivo é preparado em uma área temporária e substituído apenas após a exportação terminar. Uma falha anterior à substituição preserva o pacote original. Fechar a janela durante o salvamento aguarda essa operação terminar.

## Acordes e JSON

A detecção também está disponível no próprio card pelo botão **Analisar acordes**. Ele prepara a mixagem atual inteira e executa o Chordino no WSL, usando a infraestrutura de análise existente. O botão **Cancelar** interrompe a operação; falhas ou cancelamento preservam a análise anterior. O resultado atualiza o contexto musical e pode ser preservado com **Salvar alterações** no .panda.

Durante a reprodução, o acorde atual fica destacado e a opção **Rolar lista** mantém esse evento visível. A atualização acompanha o relógio da letra, incluindo mudanças de posição e retorno do loop. Intervalos sem evento não mantêm um acorde anterior destacado.

Clicar em um acorde move a posição para o início do evento e atualiza a letra imediatamente. Se a música estiver tocando, a reprodução continua a partir dali; se estiver parada, permanece parada na nova posição. Clicar fora do loop ativo desativa a repetição para permitir o salto. O clique funciona também sobre o acorde já destacado.

Análises novas usam os tempos da mixagem renderizada (`HarmonyTimeBase: timeline`); pacotes anteriores continuam usando os tempos do áudio de origem (`source`). Alterar cortes ou deslocamentos marca a harmonia como desatualizada e suspende o destaque até uma nova análise, evitando indicar acordes nos tempos antigos.

A harmonia importada do módulo **Acordes & Harmonia** do Tutor continua disponível. O Maestro usa os acordes recebidos para seus comentários; não treina um detector. O SongChart completo com união de letra, acordes e posições permanece uma evolução separada.

## Validação

Os testes de pacote verificam sobrescrita do arquivo original, preservação do rascunho, sincronia e mixagem alteradas, além da preservação do original quando uma fonte de áudio está ausente.

Um teste WPF em thread STA valida a abertura vazia, importação, indicação de mudanças, disponibilidade de Ctrl+S, salvamento sem diálogo e reabertura dos dados na mesma janela. Para rodá-lo com o aplicativo em uso, use um OutputPath de validação separado, como nas verificações de compilação do projeto.

Os testes de acordes cobrem intervalos e sobreposições, análise da mixagem, destaque ao avançar e voltar, invalidação após editar tempos, preservação após falha e restauração da análise mais recente no pacote. Uma verificação adicional executa o Chordino real no WSL sobre silêncio sintético local.

Os testes WPF também exercitam o clique real na linha do acorde, saída de loop, isolamento entre abas, importação de trilhas, salvamento na aba ativa e liberação das sessões. O encadeamento de download/separação é verificado com substitutos locais dos serviços, sem baixar música externa.

Os testes de recuperação restauram correções e rascunhos não exportados depois de remover o WAV original, validam a deduplicação e o uso do manifesto anterior quando o atual está corrompido. Os testes dos filtros verificam os parâmetros enviados aos motores e a preservação dos pontos fora de uma correção vocal. O `htdemucs_ft` foi carregado e executado no WSL sobre silêncio sintético local, produzindo os quatro stems esperados.


## Análises dos instrumentos e histórico

Cada card oferece **Analisar instrumento…**, com notas (Basic Pitch), acordes (motor configurado) e ritmo (Beat This). O JSON identifica a trilha por UUID persistente e registra hash do áudio, parâmetros, data, estado geral e resultado/erro de cada etapa. BPM fica vazio quando não há batidas suficientes. Falhas parciais são registradas; cancelamento preserva os resultados anteriores.

Cada execução é acrescentada ao histórico. Selecione uma execução no modal para consultar seu JSON ou use **Usar execução selecionada** para torná-la ativa. Os dados brutos anteriores permanecem intactos. Resultados da versão inicial, indexados por posição, são migrados para os IDs das trilhas ao carregar.

O histórico, resultado ativo, IDs, partes e substituições globais são incluídos no `.panda`, na sessão `.pandamix` e na recuperação das abas. O pacote instrumental usa manifesto versão 2 e não exige letra nem voz. Pacotes antigos de versão 1 continuam importáveis.

O checkpoint local de ritmo é resolvido pela variável `MAESTRINI_BEAT_THIS_CHECKPOINT`, pela preferência salva e pelo modelo instalado `D:/Laboratorio/03-Inteligencia-Artificial/Modelos/BeatThis/final0.ckpt`. Neste ambiente o checkpoint foi carregado pelo worker e a execução completa foi validada com silêncio local.

## Partes, acordes e letra

**Partes / acordes / letra…** abre três abas. Em **Partes da música**, o mesmo pipeline MSAF/Foote do Tutor analisa a mixagem atual. Os grupos A/B descrevem semelhança estrutural; não presumem automaticamente nomes como verso ou refrão. As partes organizam a lista de acordes por intervalo. Alterar a mixagem marca as partes como desatualizadas e pede nova análise antes de usá-las para organização.

Em **Acordes**, o catálogo do topo reúne os acordes da mixagem e dos resultados ativos dos instrumentos. Selecione um nome, informe o substituto e use **Trocar em toda a sessão**. A substituição é uma regra persistente de exibição, preservando os JSONs originais do histórico. Escolha a origem para consultar os acordes da mixagem ou de uma trilha, convertidos para os tempos da mesa. Clicar em um evento ou parte navega para sua posição.

Em **Letra e acordes**, os acordes aparecem sobre as palavras, associados pelos tempos. Eventos entre palavras são associados à palavra anterior; um acorde sustentado na entrada da linha também é mostrado. Os botões de acorde e palavra navegam na mesa. O acorde atual e o destaque da palavra usam o mesmo relógio do karaokê. O modal tem controles de reprodução e parada.

## Formas de onda por card

Cada instrumento ou voz possui sua própria forma de onda recolhível, com zoom horizontal de 1× a 16× e rolagem. Várias podem permanecer abertas simultaneamente. Os picos carregam em segundo plano, com concorrência limitada. O clique usa o tempo da fonte e respeita cortes e deslocamentos ao navegar na mesa; regiões fora do trecho ativo não deslocam o cursor.

A **Forma de onda master**, no topo, oferece uma prévia da mixagem com zoom e navegação. Use **Atualizar forma de onda da mixagem** após mudar os ajustes. Ela é uma prévia calculada, não um osciloscópio contínuo. O controle antigo de edição por forma de onda permanece na base de código; o botão do card agora abre/recolhe a forma de onda individual.

Os testes verificam pacote instrumental, IDs estáveis após nova extração, histórico e regras globais no pacote e na restauração, abas do arranjo e zoom. A verificação com motores reais executou Basic Pitch, Chordino, Beat This e MSAF/Foote sobre silêncio sintético. Isso valida a integração; não mede a precisão musical em gravações reais.


## Eventos sobre a forma de onda e revisão vocal

As formas de onda exibem notas em azul, acordes em verde e batidas em coral. Os eventos ativos ficam dourados e compartilham o relógio audível do karaokê, incluindo latência e sincronia. Clique para navegar; use duplo clique ou o menu de contexto para editar. A seleção usa o ID do evento, distinguindo notas simultâneas de um piano. As sobreposições acompanham o zoom e a rolagem. **Revisar eventos…** no card abre o mesmo editor.

Ao clicar em uma palavra, o gráfico vocal enquadra sua duração e mostra os eventos de nota, mesmo com a reprodução parada. Uma palavra pode conter várias notas; as sílabas não são presumidas automaticamente. Clique no gráfico ou no bloco da nota para abrir a revisão no tempo selecionado.

O editor tem **Eventos e vínculos**, **Originais / referências carregadas** e **JSON da revisão**. A tabela inclui início, fim, nota/acorde, frase, palavra, trecho, tipo de vínculo, confiança original quando disponível e aprovação manual. Os vínculos de palavra inicialmente sugeridos continuam pendentes de revisão.

Para associar uma nota, selecione a frase, a palavra e o tipo **Palavra**, **Sílaba**, **Frase** ou **Letra**. Em sílabas ou letras, informe a posição inicial (começando em zero) e a quantidade de caracteres e use **Vincular ao selecionado**. **Dividir evento neste tempo** permite repartir uma nota sustentada em trechos com vínculos independentes. **Aplicar revisão** atualiza a sessão; o rascunho fica isolado até essa ação. Para a referência vocal, sobreposições de notas precisam ser resolvidas, formando uma melodia por vez. Instrumentos polifônicos mantêm notas simultâneas.

As notas da referência vocal são candidatas obtidas do contorno de afinação. Portamentos, vibrato e ataques precisam de conferência humana. Uma associação a palavra não prova divisão silábica. A coluna **Revisado** é explícita; editar ou vincular um evento devolve sua aprovação ao estado pendente.

## Reanálises, originais e JSON limpo

**Refazer notas…**, **Refazer acordes…** e **Refazer ritmo…** abrem a configuração antes de executar. Para notas instrumentais, há Basic Pitch ou o motor de piano, com limiares de início/sustentação, duração e faixa de frequência do Basic Pitch. Para voz, SwiftF0 ou PESTO, confiança, resolução e faixa vocal. Para ritmo, áudio direto ou componente percussiva (HPSS), com DBN opcional. Motores, checkpoints e dependências selecionados precisam estar disponíveis localmente; falhas preservam a revisão anterior.

Os originais de notas, acordes e ritmo por instrumento continuam no histórico de execuções. Novas extrações vocais preservam tanto a saída integral do motor quanto a referência normalizada usada pela interface. Referências de arquivos antigos são preservadas como carregadas; o programa não reconstrói uma saída bruta antiga que não existia no pacote. As referências vocais são identificadas por ID e armazenadas separadamente das revisões, evitando duplicar os pontos a cada vínculo.

Revisões aplicadas ganham versões anteriores recuperáveis pelo seletor do editor. Reanálises geram novos originais e uma proposta de eventos; não apagam os originais nem as revisões já aplicadas. A revisão manual existente é preservada nas ações rápidas de reanálise, e uma nova proposta pode ser adotada explicitamente no editor. Trocas globais de acordes continuam como regras de projeção da sessão; os JSONs brutos permanecem preservados.

**Exportar JSON revisado…** oferece **somente eventos aprovados** ou **rascunho completo com pendências**. O formato `panda-reviewed-chart` exporta voz, acordes e batidas com IDs, proveniência, vínculos de letra e tempos projetados para a mesa. Mantém também os tempos de origem. BPM é derivado das batidas incluídas, quando existem intervalos suficientes. Eventos fora dos cortes não são incluídos; intervalos que cruzam um corte são limitados ao trecho ativo.

Os vínculos guardam a revisão da letra. Se a letra sincronizada mudar, os vínculos antigos são sinalizados e excluídos da exportação de aprovados até nova conferência. Rascunho de letra ainda não realinhado é indicado no JSON; o texto temporizado exportado é o sincronizado. Partes estruturais desatualizadas também são sinalizadas.

Os dados de revisão, vínculos, versões, referências e saídas brutas ficam no `.panda`, na sessão e na recuperação das abas. O JSON limpo é uma projeção para trabalho posterior. Ele ainda exige revisão de compasso, duração rítmica, quantização e paginação antes de gerar uma partitura no estilo Real Book; esta etapa não gera automaticamente essa partitura.

Os testes verificam mudança de notas dentro da mesma palavra, vínculo por sílaba, divisão de evento, isolamento do original, seleção de notas simultâneas por ID, clique/edição nas sobreposições, exportação de aprovados, invalidação de vínculo após mudança da letra e restauração completa das revisões e originais.


### Editor livre e painéis de análise

A revisão de acordes/notas abre em uma janela independente sem bloquear a mesa. Há uma janela por trilha: abrir novamente seleciona o evento na janela existente. **Aplicar revisão** atualiza a mesa e mantém o editor aberto. Alterações ainda não aplicadas são rascunhos separados, preservados no `.panda` e na recuperação das abas; não entram como revisão aprovada.

O gráfico da revisão mostra a onda junto às notas, acordes e batidas. Use Zoom (ou Ctrl + roda do mouse), Altura e Notas/onda para ajustar a visualização. **Onda atrás** sobrepõe a onda às notas; desmarcada, a onda fica abaixo. Cada camada pode ser ocultada.

As seções do editor e as ondas têm alças inferiores para ajustar a altura, aplicada ao soltar. Os divisores entre letra, análises e mesa também usam prévia. Controles da mesa, letra, Maestro, acordes e gráficos podem ser recolhidos. As ondas individuais começam recolhidas e só carregam os picos quando visíveis; a lista de trilhas usa virtualização e compartilha um cache limitado de picos.

Ao redimensionar a janela principal ou a revisão, o conteúdo mantém o tamanho anterior durante o arraste e recalcula o layout ao soltar. As atualizações visuais de reprodução ficam suspensas nesse intervalo. Isso reduz o trabalho de layout; não representa uma medição de ganho de FPS em todas as máquinas.


### União, seleção e organização da mesa

No editor, Ctrl/Shift na tabela seleciona várias linhas; Ctrl + clique no gráfico acrescenta ou remove uma seleção. A seleção aparece nos dois lugares, com rolagem para o evento. **Juntar selecionados** une notas ou acordes do mesmo tipo: o intervalo resultante vai do primeiro início ao último fim, preenchendo eventuais lacunas. Para nomes diferentes, informe o campo **Resultado** (por exemplo, `F#4` ou `Am7`). O resultado recebe um novo ID e guarda `mergedFrom`, perde a aprovação anterior e exige nova revisão; vínculos incompatíveis de sílabas/palavras são removidos. Os resultados originais da IA continuam preservados.

A aba **Letra + acordes**, no próprio painel da letra, empilha acordes sobre suas palavras. Clicar na palavra ou no acorde navega para o trecho correspondente. O acompanhamento destaca a palavra atual; harmonia desatualizada não é exibida como sincronizada.

Cada trilha possui um cabeçalho recolhível que oculta todos os controles e a onda. **Excluir trilha** remove a trilha da sessão e mantém o arquivo de áudio original. As demais trilhas mantêm seus IDs e ajustes; letra é mantida mesmo se a voz for removida. Análises dependentes da mixagem ficam desatualizadas após a exclusão.

Durante o arraste da borda, a mesa e as janelas WPF auxiliares exibem uma imagem temporária do conteúdo. A árvore visual fica desconectada até soltar, quando o conteúdo original é restaurado. Isso evita que tabelas e formas de onda continuem participando do layout durante o redimensionamento. A seleção de eventos também atualiza apenas seus destaques, sem reconstruir o gráfico inteiro.


### Desfazer, limites de tempo e layout salvo

O editor possui **Desfazer/Refazer** (Ctrl+Z/Ctrl+Y) para junções, divisões, edição das células, vínculos e ajustes de início/fim. O histórico do rascunho permanece enquanto a janela está aberta (até 40 etapas). Após desfazer ou refazer no editor, use **Aplicar revisão** para levar o resultado à mesa. Os campos de texto mantêm seu desfazer de digitação enquanto estão em edição.

Na mesa, **Desfazer edição/Refazer edição** recupera trilhas excluídas, revisões aplicadas e trocas universais de acordes (até 20 etapas na sessão atual). Trilhas recuperadas voltam com os mesmos IDs e posições; o nível e o pan das trilhas que continuaram na mesa são mantidos. Abrir outro pacote na mesma sessão limpa esse histórico. A pilha de desfazer não é gravada no `.panda`.

Divisões e alterações de tempo mantêm a tabela em ordem cronológica. Selecionar a célula **Início (s)** ou **Fim (s)** ativa esse limite na onda: um clique marca o tempo. Os marcadores verde (início) e vermelho (fim) também podem ser arrastados. Durante o arraste há uma prévia; ao soltar, o evento e a tabela são atualizados. Limites invertidos são rejeitados e qualquer alteração exige revisão novamente.

O `.panda` e a recuperação de abas guardam `viewLayout`: cards recolhidos, alturas das ondas/seções, divisores de linhas e colunas, aba de leitura, zoom horizontal/vertical, distribuição notas/onda, camadas visíveis e rolagem. A configuração dos gráficos e do editor é vinculada ao ID estável da trilha. O tamanho da janela do editor também é lembrado; abrir um pacote não abre automaticamente todas as janelas de revisão. Pacotes antigos usam os valores padrão.


### Filtros, colunas e múltiplas ordenações

A tabela da revisão tem seletores independentes **Notas**, **Acordes** e **Batidas** por trilha. Por exemplo, um violão pode mostrar apenas acordes e batidas. O contador mostra quantos eventos estão visíveis e quantos existem. Os filtros mantêm os eventos no rascunho, no JSON e no `.panda`; selecionar no gráfico um tipo oculto informa que o filtro precisa ser alterado. Os seletores de notas, acordes e batidas são compartilhados com o gráfico da revisão e com a onda da mesma trilha; a exibição do áudio e o zoom mantêm seus próprios controles.

Use **Colunas…** para escolher as informações visíveis (tempos, nota/acorde, frase, palavra, sílaba, confiança, revisão etc.). A tabela mantém ao menos uma coluna visível. Em **Ordenação por prioridade**, adicione critérios, escolha crescente/decrescente e mova as regras com ↑/↓. Também é possível combinar cabeçalhos com Shift + clique. A primeira regra prevalece; início, fim e ID resolvem os empates. **Ordem temporal** restaura início/fim crescentes. Dividir um evento respeita a ordenação selecionada.

Filtros, colunas e regras são gravados em `viewLayout.tables`, por ID de trilha, junto com os outros ajustes do `.panda` e da recuperação das abas. As preferências de visualização não entram no histórico de alterações musicais.

### Alinhamento da letra com os acordes

Na mesa e no modal de arranjo, cada frase usa faixas compartilhadas para acordes e palavras. Palavras sem acorde mantêm seu lugar na faixa inferior, inclusive quando os acordes vizinhos ocupam várias linhas. Os acordes aparecem em etiquetas douradas com fonte monoespaçada; a letra tem fonte maior e fundo azul. O acompanhamento usa fundo e sublinhado azul, mantendo as medidas do texto durante a reprodução.


### Filtros sincronizados e presets por instrumento

Notas, acordes e batidas usam uma preferência única por ID de trilha. Alterar os filtros na tabela atualiza o gráfico da revisão e as sobreposições da forma de onda dessa trilha; alterar as camadas de eventos na onda ou no gráfico também atualiza a tabela aberta. A mesma ligação vale para a prévia master e sua revisão. Outras trilhas mantêm suas preferências. Zoom, rolagem, o áudio da onda e as opções de onda atrás/abaixo são independentes.

O seletor **Preset do instrumento** oferece: violão (acordes e batidas), guitarra (notas e acordes), voz e baixo (notas e batidas), bateria (batidas), piano e todos os eventos. Presets mudam apenas os tipos visíveis, mantendo as colunas e a ordenação escolhidas. Alterações manuais passam para **Personalizado**.

Para criar um preset, ajuste os filtros, digite um nome e use **Salvar preset…**. Os presets personalizados ficam disponíveis nas revisões abertas deste pacote. Salvar o `.panda` grava a biblioteca em `viewLayout.presets` e a escolha de cada trilha em `viewLayout.tables["editor:<id>"].presetId`, junto com os próprios filtros. A recuperação das abas também guarda essas informações. Pacotes anteriores passam a usar o filtro da tabela como referência; se ele não existir, usam as camadas previamente salvas na onda. Ocultar eventos mantém todas as análises e o JSON integral preservados.


### Preset automático pelo nome

Trilhas novas recebem o preset ao reconhecer nomes como `vocals`, `voz`, `baixo`/`bass`, `bateria`/`drums`, `piano`/`keys`, `violão`/`acoustic guitar` e `guitarra`/`guitar`. A detecção trata acentos, números e separadores. Nomes desconhecidos mantêm todos os tipos disponíveis. A indicação **Automático pelo nome** identifica essa origem. Uma escolha existente no pacote, inclusive filtros personalizados, tem prioridade; trocar o preset manualmente grava a escolha e impede uma nova substituição automática ao reabrir. O estado fica em `presetWasAutomatic` junto do preset e dos filtros por ID de trilha.

### Exclusão, revisão em lote e reprodução na correção

No gráfico, selecione um evento e use Delete, **Excluir selecionados** ou o menu de contexto. A exclusão fica no rascunho e pode ser desfeita. **Selecionar todos visíveis**, **Marcar seleção revisada** e **Revisar todos visíveis** permitem conferir lotes; tipos ocultos não são aprovados pelo comando de todos visíveis. Vínculos desatualizados precisam ser corrigidos antes da aprovação.

**Play da mesa**, **Pausar** e **Ouvir desde a seleção** usam a reprodução da mesa, seus canais e seus volumes. O cursor acompanha o áudio na mesma base de tempo da onda e a opção **Seguir reprodução** desloca a visualização quando necessário. Clicar no gráfico também posiciona a reprodução. A janela continua permitindo o uso da mesa principal.

### Palavras como eventos editáveis

Quando existe letra, a revisão recebe eventos `word`, exibidos na faixa **Palavras** do gráfico e na tabela. O controle Palavras é compartilhado com a tabela e as ondas, independentemente do preset de notas/acordes/batidas. Arraste o corpo da palavra para deslocar seu intervalo, arraste os limites para ajustar início/fim ou edite o texto e os tempos na tabela. O menu do gráfico permite dividir no ponto clicado; o campo **Dividir palavra após caractere** permite definir a divisão textual. Com o campo vazio, a divisão é proporcional ao tempo. As partes permanecem unidas na frase, sem inserir espaços dentro da palavra (`join_with_previous`).

**Aplicar revisão** atualiza a letra e seus tempos. A letra original fica em `review.originalLyrics`; rascunhos e revisões guardam os eventos, IDs de origem e escopo de palavras. Palavras fora do trecho editado são preservadas. Sobreposições e alterações em outra revisão são rejeitadas. Use **Recarregar palavras da letra** para atualizar uma janela cuja letra mudou; a etapa anterior fica no desfazer. Depois de aplicar uma alteração textual, o histórico local começa uma nova base de palavras; **Desfazer edição** na mesa recupera a alteração aplicada. Vínculos antigos de notas com a letra exigem nova revisão.

### PDF da revisão

**Exportar PDF…** gera um relatório A4 dos eventos visíveis, com gráficos por tempo, referência da onda quando carregada, tabela e letra de referência quando Palavras está habilitado. A tabela segue a ordenação escolhida. O PDF contém a revisão atual do editor, inclusive alterações ainda não aplicadas, e os indicadores Revisado/Pendente. A exportação não altera as análises, a letra ou os áudios. Trata-se de um relatório de revisão; a partitura vocal fica no gerador separado **Real Book / letra com acordes**.


### Partitura vocal estilo Real Book e cifra temporal

Use **Partitura vocal / cifra…** no karaokê ou **Real Book / letra com acordes…** na revisão. A janela oferece duas prévias PDF: pauta vocal com acordes e letra vinculada, e letra com acordes espaçada pelo tempo. O botão **Exportar PDF da aba** salva os mesmos bytes exibidos na prévia. Atualize as prévias depois de alterar as opções ou a revisão; a geração não acompanha a reprodução nem redesenha continuamente durante o redimensionamento.

A fonte é escolhida por ID de trilha: voz para notas/palavras e mixagem ou instrumento para acordes. Só entram eventos **Revisado**, com análise válida e vínculos compatíveis com a letra atual; eventos pendentes ou antigos ficam de fora e aparecem no aviso. Rascunhos aprovados nas janelas abertas também podem ser usados. Os tempos são convertidos para a linha do tempo da mesa antes da notação. Filtros de visualização da tabela não removem eventos aprovados da partitura.

Confira BPM (pulsação de semínima), compasso, início da grade e quantização. Havendo batidas revisadas, a mediana dos intervalos sugere o BPM; sem elas, o ponto de partida é 120 BPM. A grade oferece colcheias, semicolcheias, fusas e colcheias tercinadas. Pausas preenchem os compassos; notas longas são divididas com ligaduras, inclusive nas viradas de compasso. Notas simultâneas na voz e colisões irrecuperáveis na grade são rejeitadas para evitar perda silenciosa de alturas ou sílabas. As opções e as seleções de trilha ficam em `viewLayout.leadSheet` no `.panda` e na recuperação das abas.

Sílabas vêm dos vínculos revisados de nota (`syllable`/`letter`) ou dos segmentos de palavra revisados, incluindo `join_with_previous`. A ferramenta mantém a divisão textual fornecida: palavras ainda não divididas permanecem inteiras. Vínculos repetidos da mesma sílaba são tratados como melisma; onsets de sílabas dentro de uma nota sustentada criam articulações da mesma altura, sem alterar o evento original. Texto sem nota correspondente continua identificado no aviso e na cifra temporal. Para detalhar sílabas, divida/vincule no editor e revise os eventos.

O espaçamento usa os tempos musicais e margens mínimas para não sobrepor os textos. Pausas maiores deixam espaços maiores entre as palavras. A pauta adapta a quantidade de compassos por sistema ao conteúdo; a cifra temporal quebra trechos densos em mais linhas. O PDF usa a melodia aprovada, acordes acima da pauta e letra abaixo, sem completar notas ou trechos ausentes.

Na mesa desktop, **Salvar só a mixagem** grava volume master, volume por faixa, pan, canais ativos, mute e solo em um pacote aberto. O comando preserva o conteúdo da partitura e dos demais arquivos do pacote. Use **Salvar alterações** para gravar cortes, fades, deslocamentos ou outras edições da sessão.
