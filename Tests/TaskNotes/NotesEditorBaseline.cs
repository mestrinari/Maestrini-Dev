using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using HtmlAgilityPack;
using ICSharpCode.AvalonEdit;
using MaestriniDev.Services;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Apresentacao.AvalonEdit;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;
using MaestriniDev.Windows;

internal static class NotesEditorBaseline
{
    public static void Run(Action<bool, string> check)
    {
        // Keep the window unloaded so this case does not open its auxiliary tool window.
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            var language = (ComboBox)window.FindName("LanguageBox");
            var format = (Button)window.FindName("FormatButton");
            language.SelectedItem = language.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Content, "TXT"));
            const string original = "Título  \r\n\ttexto  ";
            window.DocumentText = original;
            editor.Document.UndoStack.ClearAll();
            format.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(window.DocumentText == $"Título  {Environment.NewLine}  texto" && format.IsEnabled,
                "Notes WPF aligns TXT columns through the regular button and preserves the other lines");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == original, "Notes WPF undo recovers the exact original text after formatting");
        }
        finally { window.Close(); }

        try
        {
            NoteFormatter.FormatAsync("{invalid", "JSON", 2, CancellationToken.None).GetAwaiter().GetResult();
            throw new InvalidOperationException("Expected invalid JSON to fail formatter validation.");
        }
        catch (System.Text.Json.JsonException)
        {
            check(true, "Notes formatter rejects invalid JSON before invoking Prettier");
        }
    }
    public static void TestFormatSnapshot(Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window = new ConsoleWindow();
        try
        {
            window.DocumentText = "original";
            window.ChooseIndent(2);
            var plainResult = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = window.FormatCurrentDocumentAsync((_, _, indent, _) =>
            {
                check(indent == 2, "Notes formatter captures the requested indentation");
                return plainResult.Task;
            });
            window.ChooseIndent(4);
            plainResult.SetResult("obsolete");
            wait(pending);
            check(!pending.Result && window.DocumentText == "original",
                "Notes rejects a formatting result generated with obsolete indentation");

            var source = new FlowDocument(new Paragraph(new Bold(new Run("texto rico"))));
            window.EnterRichTextModeFromRtfBase64(RichClipboardPaste.SaveRtfBase64(source));
            var rich = (RichTextBox)window.FindName("RichEditorBox");
            var richDocument = rich.Document;
            var before = RichClipboardPaste.SaveRtfBase64(richDocument);
            var failure = window.FormatCurrentDocumentAsync((_, _, _, _) =>
                Task.FromException<string>(new InvalidOperationException("simulated formatter failure")));
            try { wait(failure); }
            catch (InvalidOperationException error) when (error.Message == "simulated formatter failure") { }
            check(failure.IsFaulted && window.IsRichTextMode && ReferenceEquals(rich.Document, richDocument)
                && RichClipboardPaste.SaveRtfBase64(rich.Document) == before,
                "Notes preserves rich content and mode after formatting failure");

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var canceled = window.FormatCurrentDocumentAsync((_, _, _, _) => Task.FromCanceled<string>(cancellation.Token));
            try { wait(canceled); }
            catch (OperationCanceledException) { }
            check(canceled.IsCanceled && window.IsRichTextMode && ReferenceEquals(rich.Document, richDocument),
                "Notes preserves the rich document when formatting is canceled");

            var richResult = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var richPending = window.FormatCurrentDocumentAsync((_, _, _, _) => richResult.Task);
            rich.Document.Blocks.Add(new Paragraph(new Run("edição posterior")));
            richResult.SetResult("obsolete");
            wait(richPending);
            check(!richPending.Result && window.IsRichTextMode && window.DocumentText.Contains("edição posterior"),
                "Notes keeps edits made in the rich document during formatting");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
    public static void TestCSharpTypography(Action<bool, string> check)
    {
        var window = new ConsoleWindow();
        var editor = (TextEditor)window.FindName("EditorTextBox");
        var renderers = editor.TextArea.TextView.LineTransformers;
        try
        {
            window.ChooseLanguage("Markdown");
            var markdownHighlighting = editor.SyntaxHighlighting;
            window.ChooseLanguage("CS");
            window.DocumentText = "class Item {}";
            editor.Document.UndoStack.ClearAll();
            editor.Document.Insert(editor.Document.TextLength, " // edição");
            editor.Select(0, 5);
            var expected = window.DocumentText;
            var profile = FabricaPerfilTipografia.CriarPadraoRoslynCompleto();

            check(!renderers.OfType<TransformadorTipografiaAvalonEdit>().Any(), "C# retains the previous typography until a profile is applied");
            window.DefinirPerfilTipograficoCSharp(profile);
            var first = renderers.OfType<TransformadorTipografiaAvalonEdit>().Single();
            check(window.DocumentText == expected && editor.SelectionStart == 0 && editor.SelectionLength == 5
                && editor.Document.UndoStack.CanUndo, "Applying a C# profile preserves text, selection and undo");

            window.DefinirPerfilTipograficoCSharp(profile);
            check(ReferenceEquals(first, renderers.OfType<TransformadorTipografiaAvalonEdit>().Single()),
                "Reapplying a C# profile reuses the existing renderer");

            window.ChooseLanguage("Markdown");
            check(!renderers.OfType<TransformadorTipografiaAvalonEdit>().Any() && ReferenceEquals(editor.SyntaxHighlighting, markdownHighlighting),
                "Switching to Markdown detaches the C# renderer and keeps language highlighting");
            window.ChooseLanguage("CS");
            check(renderers.OfType<TransformadorTipografiaAvalonEdit>().Count() == 1, "Returning to C# reapplies the window profile");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == "class Item {}", "Edits remain undoable after switching typography and language");

            window.DefinirPerfilTipograficoCSharp(null);
            check(!renderers.OfType<TransformadorTipografiaAvalonEdit>().Any(), "The editor can restore its previous typography");
            window.DefinirPerfilTipograficoCSharp(profile);
        }
        finally { window.Close(); }
        check(!renderers.OfType<TransformadorTipografiaAvalonEdit>().Any(), "Closing Notes releases the C# renderer");
    }

    public static void TestMarkdownReading(Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            var button = (Button)window.FindName("MarkdownReadingButton");
            var reader = (FlowDocumentScrollViewer)window.FindName("MarkdownReadingView");
            var outline = (ComboBox)window.FindName("MarkdownOutline");
            var outlinePanel = (FrameworkElement)window.FindName("MarkdownOutlinePanel");
            const string source = """
                # Título Markdown

                - Item da lista

                | Campo | Valor |
                | --- | --- |
                | CPU | 42 |

                ```cs
                Console.WriteLine("olá");
                # Dentro do código
                ```

                <b>HTML literal</b>

                [Link externo](https://example.invalid/) ![Imagem](https://example.invalid/img.png)

                [Primeiro resumo](#resumo) [Segundo resumo](#resumo-1) [Sem destino](#nao-existe) [Outro arquivo](arquivo.md#resumo)

                > ## Resumo

                ## Resumo
                """;
            window.ChooseLanguage("TXT");
            check(button.Visibility == Visibility.Collapsed, "Notes hides Markdown reading for plain text");
            window.ChooseLanguage("Markdown");
            window.DocumentText = source;
            editor.Document.UndoStack.ClearAll();
            editor.Document.Insert(editor.Document.TextLength, "\n\nEdição pendente");
            editor.Select(2, 6);
            var editedSource = window.DocumentText;
            var profile = PerfilTipografia.CriarVazio("Leitura")
                .AdicionarOuAtualizarCategoria(new(PerfilTipografia.IdCategoriaTextoComum, "Texto",
                    estiloPadrao: new(sublinhado: true)))
                .AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaCabecalho, "Título",
                    estiloPadrao: new(corHex: "#AA6755", tamanhoFonte: 28)))
                .AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaLink, "Link",
                    estiloPadrao: new(corHex: "#5577AA")))
                .AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaCodigo, "Código",
                    estiloPadrao: new(familiaFonte: "Courier New", sublinhado: false, tachado: true)));
            window.DefinirPerfilTipografico("Markdown", profile);

            check(button.Visibility == Visibility.Visible, "Notes offers reading for Markdown");
            wait(window.AlternarLeituraMarkdownAsync());
            var rendered = reader.Document;
            check(reader.Visibility == Visibility.Visible && editor.Visibility == Visibility.Collapsed && rendered != null,
                "Notes opens the native Markdown reader");
            var renderedText = RichClipboardPaste.ExtractPlainText(rendered!);
            check(rendered!.Blocks.OfType<List>().Any() && rendered.Blocks.OfType<Table>().Any()
                && renderedText.Contains("Título Markdown") && renderedText.Contains("CPU")
                && renderedText.Contains("Console.WriteLine(\"olá\");"),
                "Notes renders Markdown headings, lists, tables and code");
            var externalContent = rendered.Blocks.OfType<Paragraph>().Single(paragraph =>
                new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Contains("Link externo"));
            check(renderedText.Contains("<b>HTML literal</b>") && !renderedText.Contains("example.invalid")
                && externalContent.Inlines.Cast<Inline>().All(IsTextOnly),
                "Notes displays raw HTML literally and creates no navigable link or image");
            var runs = rendered.Blocks.OfType<Paragraph>().SelectMany(paragraph => GetRuns(paragraph.Inlines)).ToArray();
            var headingRun = runs.Single(run => run.Text.Contains("Título Markdown"));
            var linkRun = runs.Single(run => run.Text.Contains("Link externo"));
            var codeRun = runs.Single(run => run.Text.Contains("Console.WriteLine"));
            check(headingRun.FontSize == 28 && HasColor(headingRun, Color.FromRgb(0xAA, 0x67, 0x55))
                && HasColor(linkRun, Color.FromRgb(0x55, 0x77, 0xAA)),
                "The Markdown reader applies the configured heading and link styles");
            check(codeRun.FontFamily.Source == "Courier New"
                && codeRun.TextDecorations.Single().Location == TextDecorationLocation.Strikethrough
                && linkRun.TextDecorations.Any(item => item.Location == TextDecorationLocation.Underline),
                "The Markdown reader applies code styles and per-property decoration overrides");

            var titles = outline.Items.Cast<ConsoleWindow.TituloLeituraMarkdown>().ToArray();
            check(outlinePanel.Visibility == Visibility.Visible
                && titles.Select(item => item.Texto).SequenceEqual(["Título Markdown", "Resumo", "Resumo (2)"])
                && titles.Select(item => item.Nivel).SequenceEqual([1, 2, 2])
                && !ReferenceEquals(titles[1].Destino, titles[2].Destino),
                "The Markdown outline lists nested and duplicate headings in document order");
            Paragraph? destination = null;
            var jump = new RequestBringIntoViewEventHandler((_, args) => destination = args.TargetObject as Paragraph);
            titles[1].Destino.AddHandler(FrameworkElement.RequestBringIntoViewEvent, jump);
            titles[2].Destino.AddHandler(FrameworkElement.RequestBringIntoViewEvent, jump);
            outline.SelectedIndex = 1;
            check(ReferenceEquals(destination, titles[1].Destino), "The first duplicate requests navigation to its paragraph");
            outline.SelectedIndex = 2;
            check(ReferenceEquals(destination, titles[2].Destino) && outline.SelectedIndex == -1,
                "The second duplicate has its own destination and can be selected again");

            var internalLinks = rendered.Blocks.OfType<Paragraph>().Single(paragraph =>
                new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Contains("Primeiro resumo"));
            var hyperlinks = internalLinks.Inlines.OfType<Hyperlink>().ToArray();
            check(hyperlinks.Length == 2 && hyperlinks.All(link => link.NavigateUri == null),
                "Only valid in-document links are interactive and they carry no navigation URI");
            destination = null;
            hyperlinks[0].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            check(ReferenceEquals(destination, titles[1].Destino), "The first in-document link targets the first heading");
            destination = null;
            hyperlinks[1].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            check(ReferenceEquals(destination, titles[2].Destino), "The second in-document link targets the repeated heading");

            wait(window.AlternarLeituraMarkdownAsync());
            check(reader.Visibility == Visibility.Collapsed && reader.Document == null && editor.Visibility == Visibility.Visible
                && window.DocumentText == editedSource && editor.SelectionStart == 2 && editor.SelectionLength == 6
                && editor.Document.UndoStack.CanUndo, "Leaving Markdown reading preserves source, selection and undo history");
            check(outline.Items.Count == 0 && outlinePanel.Visibility == Visibility.Collapsed,
                "Leaving Markdown reading releases the heading destinations");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == source, "Undo still restores the original Markdown source after reading");

            window.ChooseLanguage("TXTToMarkdown");
            wait(window.AlternarLeituraMarkdownAsync());
            check(reader.Visibility == Visibility.Visible, "Notes opens generated Markdown reports in the reader");
            window.ChooseLanguage("TXT");
            check(reader.Visibility == Visibility.Collapsed && reader.Document == null && editor.Visibility == Visibility.Visible,
                "Changing language releases the Markdown preview and restores the editor");

            window.ChooseLanguage("Markdown");
            wait(window.AlternarLeituraMarkdownAsync());
            editor.AppendText("\n\nNova edição");
            check(reader.Visibility == Visibility.Collapsed && reader.Document == null
                && editor.Visibility == Visibility.Visible && window.DocumentText.EndsWith("Nova edição"),
                "Editing the source releases the stale Markdown preview");

            const string newHeading = "# Título atualizado";
            editor.AppendText("\n\n" + newHeading);
            var headingStart = editor.Document.TextLength - newHeading.Length;
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual?.Trechos.Any(trecho =>
                trecho.Intervalo.Inicio == headingStart && trecho.Intervalo.Fim == editor.Document.TextLength) == true,
                TimeSpan.FromSeconds(5)), "Notes reclassifies the current Markdown snapshot after editing");
            window.ChooseLanguage("TXT");
            check(window.ClassificacaoTipograficaAtual == null, "Leaving Markdown stops its syntax classification");

            window.ChooseLanguage("Markdown");
            var pendente = new TaskCompletionSource<HtmlDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var token = CancellationToken.None;
            var preparando = window.AlternarLeituraMarkdownAsync((_, cancelamento) =>
            {
                token = cancelamento;
                return pendente.Task;
            });
            check(!button.IsEnabled, "Markdown reading prevents an overlapping preparation");
            editor.AppendText("\n\nEdição durante a preparação");
            check(token.IsCancellationRequested, "Editing the source cancels the Markdown preparation");
            pendente.SetResult(PreparadorLeituraMarkdown.Preparar("# Resultado anterior", default));
            wait(preparando);
            check(button.IsEnabled && Equals(button.Content, "Ler Markdown") && reader.Document == null
                && reader.Visibility == Visibility.Collapsed && window.DocumentText.EndsWith("Edição durante a preparação"),
                "An obsolete preparation leaves the preview closed and the new text in the editor");

            var falhaPendente = new TaskCompletionSource<HtmlDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var trocandoLinguagem = window.AlternarLeituraMarkdownAsync((_, _) => falhaPendente.Task);
            window.ChooseLanguage("TXT");
            window.ChooseLanguage("Markdown");
            falhaPendente.SetException(new InvalidOperationException("Falha tardia da preparação anterior."));
            wait(trocandoLinguagem);
            check(button.IsEnabled && reader.Document == null, "Changing languages discards errors from obsolete preparations");

            using var montagem = new CancellationTokenSource();
            var documento = PreparadorLeituraMarkdown.Preparar("# Um\n\n# Dois", default);
            var renderizando = ClipboardHtml.RenderPreparadoAsync(documento, (_, _) => montagem.Cancel(), montagem.Token);
            try { wait(renderizando); }
            catch (OperationCanceledException) { }
            check(renderizando.IsCanceled, "Native Markdown rendering observes cancellation between blocks");

            window.DocumentText = "Só um parágrafo.";
            wait(window.AlternarLeituraMarkdownAsync());
            check(reader.Visibility == Visibility.Visible && outline.Items.Count == 0
                && outlinePanel.Visibility == Visibility.Collapsed, "Markdown without headings keeps the navigation hidden");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    public static void TestJsonTypography(Action<bool, string> check)
    {
        var window = new ConsoleWindow();
        try
        {
            const string source = "{\"item\": -12.5}";
            var editor = (TextEditor)window.FindName("EditorTextBox");
            window.ChooseLanguage("Markdown");
            window.DocumentText = source;
            editor.Document.UndoStack.ClearAll();
            editor.AppendText("\n");
            editor.Select(2, 4);

            window.ChooseLanguage("JSON");
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "JSON" } result
                && result.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Propriedades JSON"
                    && trecho.Intervalo.Inicio == 1 && trecho.Intervalo.Comprimento == 6),
                TimeSpan.FromSeconds(5)), "Notes applies specialized JSON typography after switching from Markdown");
            check(window.DocumentText == source + "\n" && editor.SelectionStart == 2 && editor.SelectionLength == 4
                && editor.Document.UndoStack.CanUndo, "JSON typography preserves text, selection and undo");

            window.ChooseLanguage("TXT");
            check(window.ClassificacaoTipograficaAtual == null && editor.SyntaxHighlighting == null,
                "Switching from JSON to plain text releases syntax classification");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == source, "Undo restores the original source after switching languages");
        }
        finally { window.Close(); }
    }

    public static void TestCssTypography(Action<bool, string> check)
    {
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            const string source = ":root { --tema: 10px; }";
            window.ChooseLanguage("JSON");
            window.DocumentText = source;
            editor.Document.UndoStack.ClearAll();
            editor.AppendText("\n");
            editor.Select(8, 6);
            window.ChooseLanguage("CSS");

            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "CSS" } result
                && result.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Variáveis CSS"
                    && trecho.Intervalo.Inicio == 8 && trecho.Intervalo.Comprimento == 6),
                TimeSpan.FromSeconds(5)), "Notes applies CSS typography after switching from JSON");
            check(window.DocumentText == source + "\n" && editor.SelectionStart == 8 && editor.SelectionLength == 6
                && editor.Document.UndoStack.CanUndo, "CSS typography preserves text, selection and undo");
            window.ChooseLanguage("TXT");
            check(window.ClassificacaoTipograficaAtual == null && editor.SyntaxHighlighting == null,
                "Switching from CSS to plain text releases syntax classification");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == source, "Undo still restores the original CSS source");
        }
        finally { window.Close(); }
    }

    public static void TestJavaScriptTypography(Action<bool, string> check)
    {
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            const string source = "interface Modelo {}\nconst resultado = cliente?.consultar()";
            window.ChooseLanguage("JS");
            window.DocumentText = source;
            editor.Document.UndoStack.ClearAll();
            editor.AppendText("\n");
            editor.Select(0, 9);
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "JS" } js
                && js.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Propriedades e métodos"),
                TimeSpan.FromSeconds(5)), "Notes classifies member calls in JavaScript");
            window.ChooseLanguage("D.TS");
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "D.TS" } ts
                && ts.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Palavras-chave"
                    && trecho.Intervalo.Inicio == 0 && trecho.Intervalo.Comprimento == 9),
                TimeSpan.FromSeconds(5)), "Switching to TypeScript declarations updates the dialect and highlights interface");
            check(window.DocumentText == source + "\n" && editor.SelectionStart == 0 && editor.SelectionLength == 9
                && editor.Document.UndoStack.CanUndo, "Switching dialect preserves source, selection and undo");

            window.ChooseLanguage("TXT");
            check(window.ClassificacaoTipograficaAtual == null, "Leaving TypeScript releases syntax classification");
        }
        finally { window.Close(); }
    }

    public static void TestJsxTypography(Action<bool, string> check)
    {
        var window = new ConsoleWindow();
        try
        {
            var editor = (TextEditor)window.FindName("EditorTextBox");
            const string source = "const view = <Painel data-id={obj.valor} />;";
            window.ChooseLanguage("JSX");
            window.DocumentText = source;
            editor.Document.UndoStack.ClearAll();
            editor.AppendText("\n");
            editor.Select(13, 7);
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "JSX" } jsx
                && jsx.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Tags JSX"
                    && trecho.Intervalo.Inicio == 13 && trecho.Intervalo.Comprimento == 7),
                TimeSpan.FromSeconds(5)), "Notes recognizes a JSX component in the editor");

            window.ChooseLanguage("TSX");
            check(SpinWait.SpinUntil(() => window.ClassificacaoTipograficaAtual is { Linguagem: "TSX" } tsx
                && tsx.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Atributos JSX")
                && tsx.Trechos.Any(trecho => trecho.CategoriaId.Valor == "Propriedades e métodos"),
                TimeSpan.FromSeconds(5)), "TSX classifies attributes and expressions in the same component");
            check(window.DocumentText == source + "\n" && editor.SelectionStart == 13 && editor.SelectionLength == 7
                && editor.Document.UndoStack.CanUndo, "Changing between JSX and TSX preserves text, selection and undo");
            editor.Document.UndoStack.Undo();
            check(window.DocumentText == source, "Undo restores the original JSX source");
        }
        finally { window.Close(); }
    }

    private static bool IsTextOnly(Inline inline) => inline is Run
        || inline is Span span && inline is not Hyperlink && span.Inlines.Cast<Inline>().All(IsTextOnly);

    private static IEnumerable<Run> GetRuns(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Run run) yield return run;
            else if (inline is Span span)
                foreach (var nested in GetRuns(span.Inlines)) yield return nested;
        }
    }

    private static bool HasColor(Run run, Color color) => run.Foreground is SolidColorBrush brush && brush.Color == color;
}
