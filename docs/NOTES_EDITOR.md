# Editor de notas

Interface WPF com AvalonEdit. Escolha TXT, JSON, TSX, CSS ou CS e a indentação de 2/4 espaços.

- Formatar: botão ou Ctrl+Shift+F. A alteração pode ser desfeita com Ctrl+Z.
- JSON/TSX/CSS: Prettier local, executado por Node.js, sem React, WebView2 ou servidor. Requer node no PATH. O pacote é fixado em Tools/Formatter/package-lock.json e copiado para build/publicação; npm ci só é chamado se faltar a instalação local do formatador.
- CS: Roslyn, validação sintática e NormalizeWhitespace; não depende de Node.
- TXT: converte tabs para espaços, normaliza quebras e remove espaços finais, preservando a indentação existente.
- Recolher/Expandir: controles por bloco na margem ou botões para todos os blocos. Blocos são detectados pela indentação; para código minificado, formate primeiro. Texto plano precisa conter níveis de indentação para oferecer blocos.
- Arquivos abertos selecionam a linguagem pela extensão. Novos arquivos usam a extensão do tipo escolhido.
- Uma falha de sintaxe preserva o texto. Alterações durante a formatação impedem que um resultado antigo substitua o documento atual.

Build desta entrega: bin/NotesPreview, pois o executável principal estava aberto. Nenhum teste funcional ou automatizado foi executado.

Referências: https://prettier.io/docs/api e https://avalonedit.net/documentation/html/440df648-413e-4f42-a28b-6b2b0e9b1084.htm
