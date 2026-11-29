# Editor de notas

Interface WPF com AvalonEdit. Escolha TXT, JSON, TSX, CSS ou CS e a indentação de 2/4 espaços.

- Formatar: botão ou Ctrl+Shift+F. A alteração pode ser desfeita com Ctrl+Z.
- JSON/TSX/CSS: Prettier local, executado por Node.js, sem React, WebView2 ou servidor. Requer node no PATH. O pacote é fixado em Tools/Formatter/package-lock.json e copiado para build/publicação; npm ci só é chamado se faltar a instalação local do formatador.
- CS: Roslyn, validação sintática e NormalizeWhitespace; não depende de Node.
- TXT: converte tabs para espaços, normaliza quebras e remove espaços finais, preservando a indentação existente.
- Recolher/Expandir: controles por bloco na margem ou botões para todos os blocos. Blocos são detectados pela indentação; para código minificado, formate primeiro. Texto plano precisa conter níveis de indentação para oferecer blocos.
- Arquivos abertos selecionam a linguagem pela extensão. Novos arquivos usam a extensão do tipo escolhido.
- Uma falha de sintaxe preserva o texto. Alterações durante a formatação impedem que um resultado antigo substitua o documento atual.

## Rascunhos locais

- **Salvar rascunho local** ou **Ctrl+Shift+S** salva a nota na lista lateral. Salvar novamente atualiza o rascunho ativo; **Nova** inicia outra nota.
- A primeira linha não vazia fornece o título. A nota preserva texto, linguagem e indentação.
- Clique em uma nota para reabrir. Alterações pendentes passam pela confirmação de salvamento antes da troca.
- **Ctrl+S** atualiza o rascunho local quando um está aberto. Se outra janela alterou ou removeu a versão aberta, você pode salvar sua edição como cópia. **Arquivo → Salvar como arquivo…** permite exportar para um arquivo normal.
- **Excluir** remove somente o rascunho selecionado, após confirmação, mantendo o texto aberto no editor.
- Salvamento manual em `%LOCALAPPDATA%\MaestriniDev\note-drafts`, com um JSON por nota e substituição por arquivo temporário. Os rascunhos sobrevivem ao fechamento do aplicativo e ficam disponíveis até serem excluídos; não há expiração automática nem sincronização.
- Arquivos ilegíveis são preservados, e a lateral informa a quantidade que não pôde carregar.

Validação desta alteração: compilação sem avisos/erros; verificação funcional em diretório temporário de criação, atualização sem duplicação, reabertura com linguagem/indentação, persistência, isolamento de JSON inválido e exclusão individual. Layout renderizado para conferência visual.

Referências: https://prettier.io/docs/api e https://avalonedit.net/documentation/html/440df648-413e-4f42-a28b-6b2b0e9b1084.htm
