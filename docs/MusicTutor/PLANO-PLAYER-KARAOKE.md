# Player do Karaokê Panda

## Tela de reprodução

O atalho **Karaokê Panda** abre o player. A ação principal na primeira abertura é **Abrir .panda**. Com uma música carregada, o cabeçalho mostra título e artista. A letra ocupa o centro, **Curiosidades** fica à direita e o transporte fica no rodapé.

| Região | Conteúdo |
| --- | --- |
| Cabeçalho | Título e artista, **Abrir .panda**, **Fila** e **Menu** |
| Centro | Frase atual em destaque, com a anterior e a próxima em tamanho menor. O preenchimento acompanha as sílabas sincronizadas ou as palavras disponíveis no pacote. |
| Lateral | Curiosidades já salvas pelo Maestro e o título da próxima música. Em janelas estreitas, o painel abre sob demanda. |
| Rodapé | Reproduzir e pausar, próxima música, posição, volume e tela cheia |

O painel de curiosidades fica oculto quando o pacote não contém esse conteúdo. Pacotes instrumentais exibem **Instrumental**. Letras sem sincronização aparecem estáticas com esse estado indicado. Tela cheia prioriza a letra e mantém o transporte acessível pelo teclado.

## Menu e fila

- **Menu do player** reúne **Curiosidades**, **Tela cheia** e **Abrir na mesa de edição**.
- **Fila** permite selecionar vários arquivos, reordenar com teclado ou mouse, remover e **Tocar agora**. A próxima música aparece na lateral. A primeira versão guarda a fila durante a sessão do player.
- **Avanço automático** ocorre ao fim natural da música. Se um arquivo da fila estiver indisponível ou inválido, o player mostra o motivo e tenta o próximo. Pausar ou mover a posição não dispara a fila. Uma falha de áudio interrompe a reprodução e mostra o erro.
- **Mesa de edição** agrupa seus comandos em **Arquivo**, **Analisar**, **Revisar** e **Exportar**. Os parâmetros de áudio e IA ficam nos diálogos das operações correspondentes.

## Ordem de implementação

1. Criar uma janela WPF de reprodução acessível pelo atalho atual. A ação **Abrir na mesa de edição** abre o pacote em uma aba da mesa e interrompe a reprodução do player.
2. Reaproveitar a importação pelo `KaraokePackageImporter`, a mixagem do pacote e o relógio audível. Preservar cortes, offsets e ganhos. Expor o fim natural como evento distinto de pausa, seek e falhas.
3. Apresentar a letra por palavra ou sílaba e as curiosidades do pacote. Verificar teclado, foco, contraste e comportamento em tela cheia.
4. Adicionar fila com carregamento sob demanda. Validar o candidato antes de trocar a sessão atual, liberar o áudio anterior e descartar callbacks atrasados.
5. Agrupar os comandos da mesa preservando suas operações de edição e salvamento.

## Critérios de aceitação

- Abrir e tocar um pacote com letra e curiosidades diretamente no player. Confirmar os estados para pacotes instrumentais, sem curiosidades e com letra estática.
- Conferir a letra após seek, pausa e retomada em um pacote com corte e offset.
- Enfileirar três pacotes, reordenar e verificar o avanço natural e manual. Repetir com pacote inválido entre dois válidos, pausa e falha do dispositivo.
- Abrir o pacote na mesa, editar, salvar e confirmar a reprodução da versão salva.
