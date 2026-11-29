# Notes/LOG — etapa 00

## Fluxos caracterizados

| Operação | Caminho atual | Cobertura |
|---|---|---|
| Abrir e trocar de documento | `ConsoleWindow.OpenDocument`, `SetDocument`, `ConfirmDiscard` | Leitura distingue texto, RTF e TaskNotes. A abertura em diálogo e as escolhas de salvamento ficam para a homologação WPF. |
| Editar, colar e desfazer | `ConsoleWindow`, AvalonEdit, `RichClipboardPaste` | A suíte WPF existente cobre colagem rica, conversões de log e Markdown. A nova caracterização verifica que a formatação TXT pelo botão pode ser desfeita e restaura o texto exato. |
| Salvar um arquivo | `ConsoleWindow.SaveDocument` | Grava ao lado do destino e depois substitui o arquivo original. A falha de substituição do arquivo externo e os conflitos entre janelas ficam para a etapa 01. |
| Salvar e reabrir rascunhos | `SaveDraft`, `Draft_Selected`, `NoteDraftStore` | Os novos testes cobrem identidade, texto Unicode, quebras de linha, indentação, payload rico, arquivos ilegíveis e limpeza após falha na publicação. |
| Formatar e trocar de linguagem | `FormatDocumentAsync`, `NoteFormatter.FormatAsync` e `Language_Changed` | A suíte existente cobre conversões e recolhimento. O novo teste checa que JSON inválido falha antes de invocar o Prettier. |
| Classificar tipografia | `CoordenadorTipografiaDocumento`, `ServicoClassificacaoTipografia` | A suíte de Tipografia verifica estilos e herança, regiões de aplicação de regras e descarte de resultados antigos. |

## Riscos para a etapa 01

1. **Sobrescrita de rascunho por uma janela desatualizada.** Duas instâncias de `NoteDraftStore` podem gravar o mesmo ID. O cenário foi reproduzido em diretório temporário. A validação registra a ocorrência como `KNOWN`; a etapa 01 deve exigir detecção de conflito e preservação dos dois textos.
2. **Formatação pode aplicar a indentação anterior.** `FormatDocumentAsync` compara a versão do documento e a linguagem depois da operação, mas a indentação escolhida durante a espera fica fora da comparação. Este achado vem da leitura do código. A reprodução deve controlar o tempo da operação sem depender de atrasos arbitrários.
3. **Saída do modo rico antes do resultado da formatação.** `FormatDocumentAsync` chama `ExitRichTextMode` antes de validar o conteúdo. A suíte WPF precisa verificar a preservação do documento rico e do modo de edição quando a formatação falha ou é cancelada. Este achado vem da leitura do código.

## Execução

```powershell
dotnet run --project .\Tests\TaskNotes.Core\TaskNotes.Core.Tests.csproj -c Release
dotnet run --project .\Tests\Tipografia\Tipografia.Tests.csproj -c Release
dotnet run --project .\Tests\TaskNotes\TaskNotes.Tests.csproj
```

As duas suítes portáveis passaram em Release. O projeto WPF foi compilado nesta etapa. A execução dos novos testes de janela fica para o Windows. Os testes do repositório de rascunhos escrevem apenas em diretório temporário. Esta etapa acrescenta testes e registra o comportamento encontrado.
