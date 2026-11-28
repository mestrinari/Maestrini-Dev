# Tipografia manual por regras — MaestriniDev

## Instalação

1. Localize o arquivo `.cs` atual que declara `private sealed class TypographySettings` e `TokenTypographyTransformer` dentro de `ConsoleWindow`.
2. **Substitua o conteúdo desse arquivo** pelo conteúdo de `ConsoleWindow.Typography.cs` deste pacote. Não mantenha simultaneamente a classe antiga, pois haveria membros duplicados.
3. Adicione `ConsoleWindow.TypographyRules.cs` ao mesmo projeto e pasta das classes parciais de `ConsoleWindow`.
4. Mantenha `ConsoleWindow.CategoryColors.cs` existente, `EditorCubeWindow.cs` e seus XAML sem alterações.
5. Compile e teste localmente quando decidir validar; o projeto não foi executado durante a preparação deste pacote.

## Onde adicionar uma regra

Abra `ConsoleWindow.TypographyRules.cs` e insira um novo `new(...)` dentro do conjunto que melhor corresponde à regra:

- `TaskTypographyRules`: listas, marcadores, datas e pendências.
- `MarkdownTypographyRules`: títulos, links, citações e formatação Markdown.
- `CSharpTypographyRules`: sintaxe e construções C#.
- `JavaScriptTypographyRules`: JS/TS/JSX/TSX.
- `CodeTypographyRules`: padrões comuns a linguagens de programação.
- `DataTypographyRules`: JSON e CSS.

Exemplo, para reconhecer `PENDENTE` e `URGENTE` em comentários de linguagens de código:

```csharp
new(
    "Alertas próprios",
    @"\b(?:PENDENTE|URGENTE)\b",
    CodeRuleLanguages,
    priority: 110,
    region: TypographyRegion.Comment,
    options: RegexOptions.IgnoreCase
)
```

A categoria `Alertas próprios` será incluída automaticamente no modal **Cores por categoria** e no modal de tipografia. Selecione uma cor e salve; somente categorias que possuírem estilo configurado em `_tokenStyles` gerarão alteração visual personalizada.

## Parâmetros

| Parâmetro      | Finalidade                                                                     |
| -------------- | ------------------------------------------------------------------------------ |
| `category`     | Nome exibido nos modais e chave no JSON de tipografia.                         |
| `pattern`      | Regex do .NET para procurar na linha atual.                                    |
| `languages`    | Nomes exatos de `SelectedLanguage`; podem ser arrays definidos no catálogo.    |
| `priority`     | Prioridade entre regras manuais; regras maiores são aplicadas depois.          |
| `region`       | `Any`, `Comment`, `String` ou `Code`.                                          |
| `captureGroup` | Nome do grupo que deve receber o estilo, se não for a correspondência inteira. |
| `options`      | `RegexOptions` adicionais, como `IgnoreCase`.                                  |

## Exemplos de prioridade e grupos

Se a expressão for `@"\bclass\s+(?<nome>\w+)"`, definindo `captureGroup: "nome"`, apenas o nome da classe é colorido. Uma regra com `priority: 100` pode sobrescrever a cor de uma regra manual que coloriu o mesmo trecho com `priority: 50`. Os estilos de seleção continuam aplicados depois de todas as regras.

## Regras existentes migradas

- `Marcadores TODO`, somente em comentários.
- `Lista Tarefas`, em linguagens de código e Markdown.
- `Titulo Tarefas`, em Markdown, preservando o seu padrão original.

Também foram adicionados exemplos para avisos, checklists, datas, citações, negrito, links, diretivas C#, declarações C#, decorators TypeScript, funções JS, constantes, propriedades JSON e variáveis CSS.

## Correções estruturais

- A categoria de tarefas deixou de alternar entre `Lista Tarefas` e `Lista de Tarefas`.
- O `start - 2` da antiga regra `Marcadores TODO` foi eliminado. A aplicação usa exclusivamente os offsets reais da correspondência.
- O mesmo `ColorizeLine` já existente continua processando os tokens originais; o aplicador manual é chamado após as regras básicas e antes dos estilos de seleção.
- Novas categorias não precisam ser acrescentadas ao array fixo `TypographyTypes`: ele reúne automaticamente os nomes registrados.
- Regex são compiladas uma única vez e recebem limite de processamento de 100 ms por correspondência de linha.

## Limitações importantes

O `ColorizeLine` trabalha **uma linha de cada vez**. Portanto, expressões de múltiplas linhas e análise sintática contextual não são cobertas pelo novo catálogo. A identificação de regiões de comentário e string reutiliza o classificador Regex atual (`CodeTokens`) e possui suas mesmas limitações, incluindo comentários de bloco que atravessam linhas. Expressões regulares também não substituem um parser para identificar semanticamente funções, variáveis, propriedades ou tipos em todos os contextos.

Para um catálogo com centenas de regras, convém posteriormente criar indexação por linguagem, medição de desempenho, testes unitários e subdividir `TypographyRules` por linguagem. A implementação fornecida prioriza uma migração pequena e compatível com seu código atual.
