# Karaokê Panda independente

O karaokê pode ser aberto diretamente pelo item **Karaokê Panda** no menu de botão direito do Panda e pela face **ANÁLISE** do cubo de IA de Música. O menu do cubo também oferece o mesmo acesso.

A janela independente abre vazia, com a biblioteca de pacotes disponível. Não exige abrir o Tutor ou entrar na aba de stems. Escolha uma pasta com arquivos .panda ou use **Importar pacote Panda…**. O acesso anterior pela mesa continua disponível e compartilha os mesmos recursos.

Abrir um .panda pelo Windows reutiliza a mesa existente, se houver, e importa na aba ativa. Sem mesa aberta, cria uma janela de karaokê.

## Sessões em abas e entrada de áudio

A mesa organiza cada sessão em uma aba com mixer, posição, letra, análises e alterações independentes. **Nova sessão** abre uma aba vazia. **Abrir WAV / Panda em nova aba…** aceita WAV, .panda, .zip e .pandamix. O WAV começa com uma única trilha e os ajustes padrão. Abrir a mesa novamente pelo Tutor acrescenta uma aba à janela existente.

**Importar trilha…** adiciona um ou mais WAVs à aba ativa, preservando os ajustes aplicados, a letra, o rascunho e o vínculo com o pacote aberto. A análise de acordes fica desatualizada após mudar a composição da mixagem. Salvar o .panda inclui as trilhas adicionadas; uma mesa sem letra pode ser salva pelo botão **Salvar sessão…**.

O campo **Link** e **Baixar e separar** encadeiam o download WAV existente (yt-dlp/ffmpeg no WSL) e a separação Demucs (`htdemucs_6s`). O resultado abre em uma nova aba. Há indicação da etapa e um botão **Cancelar**. Falha ou cancelamento não substitui a sessão atual. Os áudios permanecem em `%LOCALAPPDATA%/Panda/Karaoke/Downloads` para que sessões salvas continuem encontrando as fontes.

Ao trocar de aba, a reprodução e o microfone da aba anterior são parados. **Ctrl+S** atua na aba ativa. As abas adicionais podem ser fechadas pelo ×, com confirmação se houver alterações. Fechar a janela aguarda o cancelamento das operações e libera todas as sessões.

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
