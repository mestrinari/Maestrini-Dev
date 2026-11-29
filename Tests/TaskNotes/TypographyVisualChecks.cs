using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Text.Json;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Apresentacao.AvalonEdit;
using MaestriniDev.Tipografia.Apresentacao.Janelas;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;
using MaestriniDev.Windows;

internal static class TypographyVisualChecks
{
    public static void Run(Action<bool, string> check)
    {
        TestEditor(check);
        TestConfiguration(check);
        TestGeometryWithoutReclassification(check);
        TestStyleInspection(check);
        TestRuleDiagnostics(check);
    }

    public static void TestProfileOverlay(string tempRoot, Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var profile = PerfilTipografia.CriarVazio("Base")
            .AdicionarOuAtualizarCategoria(new("alvo", "Alvo", estiloPadrao: new(tamanhoFonte: 19, corHex: "#223344")));
        var window = new JanelaConfiguracaoTipografia(profile);
        try
        {
            var path = Path.Combine(tempRoot, "tipografia-sobreposicao.json");
            const string overlay = """
                {"Nome":"Camada","Categorias":[{"Id":"alvo","NomeExibicao":"Alvo","EstiloPadrao":{"CorHex":"#445566"}}]}
                """;
            File.WriteAllText(path, overlay);
            var applied = window.SobreporPerfilJsonAsync(path);
            wait(applied);
            check(applied.Result && window.PerfilAtual.ObterEstiloEfetivo("alvo") is { TamanhoFonte: 19, CorHex: "#445566" }
                && profile.ObterEstiloEfetivo("alvo")?.CorHex == "#223344" && File.ReadAllText(path) == overlay,
                "Overlay updates the open profile and preserves the source profile and file");

            var combined = window.PerfilAtual;
            var invalid = Path.Combine(tempRoot, "tipografia-sobreposicao-invalida.json");
            File.WriteAllText(invalid, "{");
            var failed = window.SobreporPerfilJsonAsync(invalid);
            try { wait(failed); }
            catch (JsonException) { }
            check(failed.IsFaulted && ReferenceEquals(window.PerfilAtual, combined),
                "An invalid overlay leaves the active profile intact");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    public static void TestLinkedProfiles(string tempRoot, Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window = new JanelaComposicaoTipografica();
        try
        {
            var basePath = Path.Combine(tempRoot, "composicao-base.json");
            var overlayPath = Path.Combine(tempRoot, "composicao-camada.json");
            var path = Path.Combine(tempRoot, "visual" + RepositorioComposicaoTipografiaJson.Extensao);
            File.WriteAllText(basePath, """
                {"Nome":"Base","Categorias":[{"Id":"alvo","NomeExibicao":"Alvo","EstiloPadrao":{"CorHex":"#112233"}}]}
                """);
            File.WriteAllText(overlayPath, """
                {"Nome":"Camada","Categorias":[{"Id":"alvo","NomeExibicao":"Alvo","EstiloPadrao":{"CorHex":"#445566"}}]}
                """);
            wait(new RepositorioComposicaoTipografiaJson().SalvarAsync(path, [basePath, overlayPath]));
            wait(window.AbrirComposicaoAsync(path));
            var resolution = window.ResolverCamadasAsync();
            wait(resolution);
            check(resolution.Result.ObterEstiloEfetivo("alvo")?.CorHex == "#445566",
                "The linked composition dialog resolves the saved layer order");

            var down = (Button)window.FindName("BotaoDescer");
            down.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            resolution = window.ResolverCamadasAsync();
            wait(resolution);
            check(resolution.Result.ObterEstiloEfetivo("alvo")?.CorHex == "#112233",
                "Moving the selected layer down changes the effective precedence");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    public static void TestDefaultCSharpProfile(string tempRoot, Action<bool, string> check, Action<Task> wait)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var editorWindow = new ConsoleWindow();
        var manualWindow = new ConsoleWindow();
        try
        {
            var path = Path.Combine(tempRoot, "padrao-csharp-teste.json");
            var profile = PerfilTipografia.CriarVazio("Padrão C#");
            var repo = new RepositorioPerfilTipografiaJson();
            wait(repo.DefinirPadraoCSharpAsync(path, profile));
            editorWindow.ChooseLanguage("TXT");
            var editor = (TextEditor)editorWindow.FindName("EditorTextBox");
            editorWindow.DocumentText = "class Exemplo {}";
            editor.Select(0, 5);
            wait(editorWindow.CarregarPerfilPadraoCSharpAsync(token => repo.CarregarPadraoCSharpAsync(path, token)));
            check(!HasProfile(editorWindow), "The default C# profile leaves the plain text editor on its current rendering path");
            editorWindow.ChooseLanguage("CS");
            check(HasProfile(editorWindow) && editor.SelectionStart == 0 && editor.SelectionLength == 5
                && editorWindow.DocumentText == "class Exemplo {}", "The saved profile attaches when C# is selected and preserves the document");

            manualWindow.ChooseLanguage("CS");
            var pending = new TaskCompletionSource<PerfilTipografia?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var loading = manualWindow.CarregarPerfilPadraoCSharpAsync(_ => pending.Task);
            manualWindow.DefinirPerfilTipograficoCSharp(null);
            pending.SetResult(profile);
            wait(loading);
            check(!HasProfile(manualWindow), "A manual choice in this window wins over a pending default read");

            wait(repo.DefinirPadraoCSharpAsync(path, null));
            check(HasProfile(editorWindow), "Disabling the global default does not remove a profile from an open editor");
        }
        finally
        {
            editorWindow.Close();
            manualWindow.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        static bool HasProfile(ConsoleWindow window) => ((TextEditor)window.FindName("EditorTextBox"))
            .TextArea.TextView.LineTransformers.OfType<TransformadorTipografiaAvalonEdit>().Any();
    }

    private static void TestStyleInspection(Action<bool, string> check)
    {
        var profile = PerfilTipografia.CriarVazio("Inspeção")
            .AdicionarOuAtualizarCategoria(new("marcador", "Marcador", estiloPadrao: new(corHex: "#133557")))
            .AdicionarOuAtualizarRegraManual(new("regra-identificada", "marcador", "TODO"));
        var window = new JanelaConfiguracaoTipografia(profile);
        try
        {
            var editor = (TextEditor)window.FindName("EditorTeste");
            editor.Text = "aTODO b\n";
            editor.Select(1, 5);
            check(SpinWait.SpinUntil(() => window.InspecionarEstiloTeste(out _)?.Propriedades.Any(item =>
                item.Nome == "Cor do texto" && item.Valor is "#133557" && item.Fonte?.RegraId == "regra-identificada") == true,
                TimeSpan.FromSeconds(5)), "Style inspection reports the contributing rule at the start of a selection");
            var result = window.InspecionarEstiloTeste(out var location);
            check(result != null && location == "Linha 1 · coluna 2" && editor.Text == "aTODO b\n"
                && editor.SelectionStart == 1 && editor.SelectionLength == 5,
                "Style inspection preserves the source and selected range and reports its position");
            editor.Select(editor.Document.TextLength, 0);
            check(window.InspecionarEstiloTeste(out _) == null, "Style inspection requires a character on the current line");
        }
        finally { window.Close(); }
    }

    private static void TestRuleDiagnostics(Action<bool, string> check)
    {
        var profile = PerfilTipografia.CriarVazio("Diagnósticos")
            .AdicionarOuAtualizarCategoria(new("texto", "Texto"))
            .AdicionarOuAtualizarRegraManual(new("somente-comentarios", "texto", "TODO", regiao: RegiaoCodigo.Comentario));
        var window = new JanelaConfiguracaoTipografia(profile);
        try
        {
            var language = (ComboBox)window.FindName("ComboLinguagemTeste");
            var editor = (TextEditor)window.FindName("EditorTeste");
            var button = (Button)window.FindName("BotaoDiagnosticosRegras");
            language.SelectedItem = "TXT";
            editor.Text = "TODO";
            check(SpinWait.SpinUntil(() =>
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                return button.Visibility == Visibility.Visible;
            }, TimeSpan.FromSeconds(5)), "Rule diagnostics become visible when a preview cannot provide syntax regions");
            check(window.ObterDiagnosticosRegrasTeste().Single().Contains("somente-comentarios")
                && Equals(button.Content, "Diagnósticos (1)"), "The preview identifies the rule that was skipped");
            editor.Text = string.Empty;
            check(button.Visibility == Visibility.Collapsed && window.ObterDiagnosticosRegrasTeste().Length == 0,
                "Editing the preview immediately clears diagnostics from the previous revision");
        }
        finally { window.Close(); }
    }

    private static void TestEditor(Action<bool, string> check)
    {
        var editor = new TextEditor { Text = "abcd", FontFamily = new FontFamily("Consolas") };
        editor.Document.UndoStack.ClearAll();
        editor.AppendText("e");
        editor.Select(1, 3);

        var view = editor.TextArea.TextView;
        view.Measure(new Size(400, 100));
        view.Arrange(new Rect(0, 0, 400, 100));
        view.EnsureVisualLines();
        var endBefore = view.GetVisualLine(1).GetVisualPosition(5, VisualYPosition.LineTop);

        var profile = PerfilTipografia.CriarVazio("Decorações")
            .AdicionarOuAtualizarCategoria(new(PerfilTipografia.IdCategoriaTextoComum, "Texto", estiloPadrao:
                new(sublinhado: true, corFundoHex: "#113355")))
            .AdicionarOuAtualizarCategoria(new("regra", "Regra", estiloPadrao:
                new(sublinhado: false, corFundoHex: "#AA112233", tachado: true)));
        var result = new ResultadoClassificacao(1, "C#", [new("regra", new IntervaloTexto(1, 3), OrigemClassificacao.RegraManual)], []);
        var selection = new SobreposicaoSelecao(new(2, 1), new(sublinhado: true, corFundoHex: "#00000000", tachado: false));
        view.LineTransformers.Add(new TransformadorTipografiaAvalonEdit(() => profile, () => result, () => [selection]));
        view.EnsureVisualLines();
        var line = view.GetVisualLine(1);

        var plain = ElementAt(0);
        var rule = ElementAt(1);
        var overlay = ElementAt(2);
        check(plain.BackgroundBrush is SolidColorBrush { Color: var plainColor } && plainColor == Color.FromRgb(0x11, 0x33, 0x55)
            && HasDecoration(plain, TextDecorationLocation.Underline), "AvalonEdit renders the base background and underline");
        check(rule.BackgroundBrush is SolidColorBrush { Color: var ruleColor } && ruleColor == Color.FromArgb(0xAA, 0x11, 0x22, 0x33)
            && HasDecoration(rule, TextDecorationLocation.Strikethrough) && !HasDecoration(rule, TextDecorationLocation.Underline),
            "A rule replaces the background and can remove inherited underline");
        check(overlay.BackgroundBrush == null && HasDecoration(overlay, TextDecorationLocation.Underline)
            && !HasDecoration(overlay, TextDecorationLocation.Strikethrough) && HasDecoration(ElementAt(3), TextDecorationLocation.Strikethrough),
            "A selection style can clear background and strikeout inside its exact interval");
        var endAfter = line.GetVisualPosition(5, VisualYPosition.LineTop);
        check(Math.Abs(endBefore.X - endAfter.X) < 0.1 && editor.Text == "abcde"
            && editor.SelectionStart == 1 && editor.SelectionLength == 3 && editor.Document.UndoStack.CanUndo,
            "Decorations preserve offsets, text, selection and undo");

        VisualLineElement ElementAt(int offset) => line.Elements.First(element =>
            element.RelativeTextOffset <= offset && offset < element.RelativeTextOffset + element.DocumentLength);
    }

    private static bool HasDecoration(VisualLineElement element, TextDecorationLocation location) =>
        element.TextRunProperties.TextDecorations?.Any(decoration => decoration.Location == location) == true;

    private static void TestGeometryWithoutReclassification(Action<bool, string> check)
    {
        const string text = "class Exemplo {}";
        var editor = new TextEditor { Text = text, FontFamily = new FontFamily("Consolas") };
        editor.Select(6, 7);
        var baseId = PerfilTipografia.IdCategoriaTextoComum;
        var category = new DefinicaoCategoria(baseId, "Texto", estiloPadrao: new(tamanhoFonte: 12));
        var profile = PerfilTipografia.CriarVazio("Geometria").AdicionarOuAtualizarCategoria(category);
        using var integrator = new IntegradorEditorAvalonEdit(editor, () => "C#", profile);
        check(SpinWait.SpinUntil(() => integrator.Coordenador.UltimoResultado.Versao > 0, TimeSpan.FromSeconds(5)),
            "The editor publishes the initial classification");
        var originalResult = integrator.Coordenador.UltimoResultado;
        var view = editor.TextArea.TextView;
        view.Measure(new Size(500, 100));
        view.Arrange(new Rect(0, 0, 500, 100));
        view.EnsureVisualLines();
        var before = view.GetVisualLine(1).GetVisualPosition(text.Length, VisualYPosition.LineTop);

        category.DefinirEstiloPadrao(new(tamanhoFonte: 28, corFundoHex: "#365577"));
        integrator.DefinirPerfil(profile);
        view.EnsureVisualLines();
        var after = view.GetVisualLine(1).GetVisualPosition(text.Length, VisualYPosition.LineTop);
        check(after.X > before.X && ReferenceEquals(originalResult, integrator.Coordenador.UltimoResultado),
            "Changing font size recalculates layout with the existing syntax analysis");
        check(editor.Text == text && editor.SelectionStart == 6 && editor.SelectionLength == 7,
            "Updating layout leaves the text and selection intact");
    }

    private static void TestConfiguration(Action<bool, string> check)
    {
        var profile = PerfilTipografia.CriarVazio("Decorações").AdicionarOuAtualizarCategoria(new("alvo", "Alvo"));
        var window = new JanelaConfiguracaoTipografia(profile);
        try
        {
            Field<TextBox>("CampoCategoriaId").Text = "alvo";
            Field<TextBox>("CampoCategoriaNome").Text = "Alvo";
            Field<TextBox>("CampoCorFundoHex").Text = "#88446688";
            Field<CheckBox>("CaixaTachado").IsChecked = true;
            Field<CheckBox>("CaixaSublinhado").IsChecked = false;
            Field<Button>("BotaoAplicarCategoria").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(profile.ObterEstiloEfetivo("alvo") is { CorFundoHex: "#88446688", Tachado: true, Sublinhado: false },
                "Category settings apply the background and all decoration states");

            Field<ComboBox>("ComboRegraCategoria").Text = "alvo";
            Field<TextBox>("CampoRegraId").Text = "regra-teste";
            Field<TextBox>("CampoRegraRegex").Text = "alvo";
            Field<TextBox>("CampoRegraCorFundoHex").Text = "#00000000";
            Field<CheckBox>("CaixaRegraTachado").IsChecked = false;
            Field<CheckBox>("CaixaRegraSublinhado").IsChecked = null;
            Field<Button>("BotaoAplicarRegraManual").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(profile.RegrasManuais.Any(rule => rule.Id == "regra-teste")
                && profile.ObterEstiloEfetivo("alvo") is { CorFundoHex: "#00000000", Tachado: false, Sublinhado: null },
                "Manual rule settings support transparent background and explicit or inherited decorations");
        }
        finally { window.Close(); }

        T Field<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
    }
}
