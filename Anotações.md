# Planejamento técnico — Migração do Highlighting C# para Roslyn

WPF

`AvalonEdit`

Roslyn

C#

---

## 1. Objetivo da implementação

  Substituir a classificação de código C# baseada em expressões regulares por uma solução que utilize o Roslyn, mantendo o sistema atual de personalização de tipografia do editor.

  Atualmente, sua classe `TokenTypographyTransformer` utiliza expressões regulares como:

  - `CodeTokens`
  - `MemberTokens`
  - `TodoTokens`
  - Esse mecanismo identifica palavras pelos seus padrões textuais, sem compreender completamente o contexto sintático.
  - O Roslyn permitirá identificar elementos reais da linguagem C#, utilizando sua árvore sintática (`SyntaxTree`), formada por nós, tokens e informações auxiliares, incluindo comentários.
  - Microsoft Learn
  - +1
  - A migração deverá preservar as funcionalidades já existentes: cores, famílias tipográficas, tamanhos, pesos, configurações por categoria e salvamento em JSON.

---

## 2. Arquitetura proposta

  `AvalonEdit` — Documento C#

  Edição e eventos de alteração

  `RoslynSyntaxService`

  Parse, árvore sintática e tokens

  `RoslynClassificationService`

  Classificação e mapeamento de categorias

  `TokenTypographyTransformer`

  Aplicação dos estilos no `AvalonEdit`

  Editor renderizado

  Cores, fontes, tamanhos e pesos personalizados

  A principal mudança será separar a análise sintática da renderização visual. O Roslyn não substituirá o `AvalonEdit`; fornecerá os intervalos que o `AvalonEdit` deverá formatar.

---

## 3. Etapas de implementação

  Etapa 1 — Preparação das dependências

  Adicionar Microsoft.CodeAnalysis.CSharp para processamento sintático e verificar a compatibilidade com o framework .NET do projeto. A classificação completa de IDE poderá utilizar posteriormente Microsoft.CodeAnalysis.CSharp.Workspaces e a API Classifier.GetClassifiedSpansAsync, que opera sobre documentos Roslyn.

  Microsoft Learn

  +1

  Manter o `AvalonEdit` e a estrutura atual do editor.

  Etapa 2 — Criar o analisador sintático

  Implementar `RoslynSyntaxService`, responsável por transformar o texto do editor em uma `SyntaxTree` e localizar `SyntaxNode`, `SyntaxToken` e SyntaxTrivia.

  O resultado deverá conter a categoria identificada e as posições exatas de início e fim, sem aplicar qualquer formatação visual.

  Etapa 3 — Mapear as categorias de tipografia

  Criar `RoslynClassificationService` para associar os elementos sintáticos do C# às categorias existentes em _tokenStyles.

  A identificação deverá distinguir declarações, invocações, literais, comentários, operadores e palavras-chave.

  Etapa 4 — Integrar ao `AvalonEdit`

  Refatorar `TokenTypographyTransformer` para consumir os intervalos classificados pelo Roslyn.

  Reutilizar `ApplyRange`(), `ChangeLinePart`() e as propriedades atuais de `TypographySettings`, evitando reimplementar o sistema visual.

  Etapa 5 — Regras personalizadas e precedência

  Preservar os marcadores TODO, FIXME e HACK com uma análise específica dos comentários retornados pelo Roslyn.

  Estabelecer a ordem de aplicação: estilo comum, classificação sintática, regras personalizadas e, por último, formatação manual da seleção.

  Etapa 6 — Desempenho e atualização incremental

  Executar o parsing fora da thread de interface, cancelar análises obsoletas e armazenar os resultados por versão do documento.

  Utilizar debounce inicial ajustável e evitar processar o documento inteiro dentro de `ColorizeLine`().

  Etapa 7 — Validação e migração definitiva

  Validar arquivos pequenos e grandes, strings multilinha, comentários, interpolação, generics, LINQ, atributos e código incompleto durante a digitação.

  Comparar os resultados com o mecanismo anterior antes de remover as expressões regulares de C#.

---

## 4. Categorias de classificação

  A estrutura atual de `TypographyTypes` será mantida inicialmente.

  Categoria atual

  Identificação planejada

  Texto comum

  Estilo-base do documento

  Palavras-chave

  `SyntaxKind` de palavras-chave

  Tipos e classes

  Declarações e referências a tipos

  Strings

  Literais, strings verbatim, raw e interpoladas

  Números

  Tokens de literais numéricos

  Comentários

  `SyntaxTrivia` de comentários

  Operadores

  Tokens de operadores C#

  Propriedades e métodos

  Declarações e invocações, com expansão semântica posterior

  Marcadores TODO

  Regra específica dentro de comentários

  As categorias de Markdown, JSX e demais linguagens continuarão independentes nesta migração.

  Distinção importante: a análise sintática não resolve todos os nomes de símbolos. Para distinguir com precisão uma propriedade de um campo, ou identificar a definição de um método em outro arquivo, será necessária classificação semântica usando `SemanticModel` ou o classificador de documentos do Roslyn. Essa será uma evolução posterior.

  Microsoft Learn

  +1

---

## 5. Organização de arquivos

  Estrutura sugerida para separar as responsabilidades:

  - Windows/Editor/Services/
  - RoslynSyntaxService.cs
  - Parsing e gerenciamento da árvore sintática
  - RoslynClassificationService.cs
  - Identificação e normalização das categorias
  - RoslynDocumentCoordinator.cs
  - Atualizações, cancelamento e sincronização
  - Windows/Editor/Models/
  - SyntaxStyleSpan.cs
  - Categoria, offset inicial e comprimento
  - Windows/
  - ConsoleWindow.Typography.cs
  - Modal, preferências e aplicação visual existentes

---

## 6. Requisitos críticos de desempenho

  O atual `ColorizeLine`(`DocumentLine` line) é executado durante a renderização das linhas do AvalonEdit. Ele não deverá analisar uma árvore sintática completa a cada execução. A API de transformação visual já trabalha com offsets e intervalos do documento, o que permite aproveitar os resultados do Roslyn diretamente.

  GitHub

  +1

  O comportamento desejado será:

  - Processar apenas documentos C#.
  - Manter uma árvore sintática por documento aberto.
  - Atualizar a análise após alterações de conteúdo.
  - Reutilizar classificações enquanto não houver modificações relevantes.
  - Descartar resultados cuja versão não corresponda à versão atual do texto.
  - Aplicar na interface apenas os intervalos que cruzam a linha renderizada.
  - Suportar comentários e strings multilinha sem perder suas classificações.
  - O Roslyn oferece suporte a árvores imutáveis e atualização incremental, recursos adequados para essa arquitetura.
  - Microsoft Learn
  - +1

---

## 7. Critérios de aceitação

  Checklist de implantação

  0/8

  Os arquivos C# são classificados sem depender de `CodeTokens` e MemberTokens.

  Palavras-chave, tipos, comentários, strings e operadores recebem suas categorias corretas.

  Strings e comentários multilinha mantêm a formatação entre linhas.

  TODO, FIXME e HACK só recebem estilo especial dentro de comentários.

  As alterações de cores, fontes, pesos e tamanhos continuam funcionando.

  As preferências existentes em EditorTypography.json permanecem compatíveis.

  A digitação permanece responsiva e resultados antigos não sobrescrevem alterações recentes.

  Arquivos Markdown e demais linguagens continuam funcionando como antes.

---

## 8. Escopo recomendado para a primeira versão

  A primeira versão deverá implementar Roslyn sintático + regras personalizadas + `AvalonEdit`, sem incorporar inicialmente compilação completa, referências de projetos, `IntelliSense` ou análise semântica de toda a solução.

  Isso mantém a implementação controlada e permite substituir a parte mais frágil das expressões regulares sem comprometer as funcionalidades atuais.

  A evolução semântica poderá ser adicionada posteriormente para diferenciar interfaces, classes, propriedades, campos, métodos e referências entre arquivos com maior precisão.

  Resultado esperado: um editor de C# com classificação sintática confiável, tipografia inteiramente personalizável por categoria e melhor manutenção das regras de formatação, sem abandonar sua arquitetura WPF atual.