# Karaokê Panda independente

O karaokê pode ser aberto diretamente pelo item **Karaokê Panda** no menu de botão direito do Panda e pela face **ANÁLISE** do cubo de IA de Música. O menu do cubo também oferece o mesmo acesso.

A janela independente abre vazia, com a biblioteca de pacotes disponível. Não exige abrir o Tutor ou entrar na aba de stems. Escolha uma pasta com arquivos .panda ou use **Importar pacote Panda…**. O acesso anterior pela mesa continua disponível e compartilha os mesmos recursos.

Abrir um .panda pelo Windows reutiliza a janela independente de karaokê, se houver, ou cria uma. Isso não substitui a sessão de uma mesa de stems que esteja aberta separadamente.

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

A detecção de acordes já existe no módulo **Acordes & Harmonia** do Tutor, com resultado estruturado. Quando a mesa é aberta a partir dessa análise, a harmonia disponível é repassada ao Maestro e pode viajar no contexto JSON do .panda.

O Maestro usa os acordes recebidos para seus comentários. Ele não treina um detector de acordes nem cria a harmonia a partir das medições de volume. O novo SongChart completo com união de letra, acordes e posições permanece uma evolução separada; esta mudança adiciona acesso independente e edição/salvamento dos pacotes.

## Validação

Os testes de pacote verificam sobrescrita do arquivo original, preservação do rascunho, sincronia e mixagem alteradas, além da preservação do original quando uma fonte de áudio está ausente.

Um teste WPF em thread STA valida a abertura vazia, importação, indicação de mudanças, disponibilidade de Ctrl+S, salvamento sem diálogo e reabertura dos dados na mesma janela. Para rodá-lo com o aplicativo em uso, use um OutputPath de validação separado, como nas verificações de compilação do projeto.
