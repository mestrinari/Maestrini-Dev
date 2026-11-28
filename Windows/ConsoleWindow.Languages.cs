using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private Window? _languageDialog;

    internal void OpenLanguageOptions(string? language = null)
    {
        _languageDialog?.Close();
        var dialog = CreateEditorToolWindow("Linguagem, formatação e validação", 560, 460);
        _languageDialog = dialog;
        dialog.Closed += (_, _) => { if (ReferenceEquals(_languageDialog, dialog)) _languageDialog = null; };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = "Tipo de arquivo", FontSize = 18, FontWeight = FontWeights.SemiBold });
        var picker = new ComboBox
        {
            ItemsSource = NoteLanguages.All, DisplayMemberPath = "Label",
            SelectedItem = NoteLanguages.Get(language ?? SelectedLanguage),
            Height = 34, Margin = new Thickness(0, 12, 0, 12)
        };
        panel.Children.Add(picker);
        var extension = new TextBlock { Foreground = Brushes.LightSkyBlue, Margin = new Thickness(0, 0, 0, 12) };
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(extension);
        panel.Children.Add(description);
        var actions = new WrapPanel();
        var apply = new Button { Content = "Usar linguagem", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        var format = new Button { Content = "Formatar documento", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        var validate = new Button { Content = "Validar sintaxe", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        var formatLogCs = new Button { Content = "⚡ Formatar Log em C# (Object Initializers)", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        var formatTxtJson = new Button { Content = "{ } Formatar TXT em JSON", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        var formatTxtMd = new Button { Content = "📝 Formatar TXT em Markdown (.md)", Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 8) };
        actions.Children.Add(apply); actions.Children.Add(format); actions.Children.Add(validate);
        actions.Children.Add(formatLogCs); actions.Children.Add(formatTxtJson); actions.Children.Add(formatTxtMd);
        panel.Children.Add(actions);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.LightSkyBlue };
        panel.Children.Add(feedback);
        void UpdateLanguage()
        {
            if (picker.SelectedItem is not NoteLanguage chosen) return;
            extension.Text = $"Extensão: .{chosen.Extension}    •    Atual: {SelectedLanguage}";
            description.Text = chosen.Description;
            validate.IsEnabled = chosen.CanValidate;
            feedback.Text = "";
        }
        picker.SelectionChanged += (_, _) => UpdateLanguage();
        apply.Click += (_, _) =>
        {
            if (picker.SelectedItem is not NoteLanguage chosen) return;
            ChooseLanguage(chosen.Id);
            UpdateLanguage();
            feedback.Text = "Linguagem aplicada. O texto foi preservado.";
        };
        format.Click += async (_, _) =>
        {
            if (picker.SelectedItem is not NoteLanguage chosen) return;
            ChooseLanguage(chosen.Id);
            await FormatDocumentAsync();
            if (dialog.IsLoaded) UpdateLanguage();
        };
        formatLogCs.Click += (_, _) =>
        {
            FormatLogToCSharp();
            picker.SelectedItem = NoteLanguages.Get("C#LogTOJSON");
            if (dialog.IsLoaded)
            {
                UpdateLanguage();
                feedback.Text = "Log formatado em blocos C# (Object Initializers) conforme as regras de C#LogTOJSON.";
            }
        };
        formatTxtJson.Click += (_, _) =>
        {
            FormatTxtToJson();
            picker.SelectedItem = NoteLanguages.Get("C#LogTOJSON");
            if (dialog.IsLoaded)
            {
                UpdateLanguage();
                feedback.Text = "Texto/log convertido e formatado em JSON estruturado (.json).";
            }
        };
        formatTxtMd.Click += (_, _) =>
        {
            FormatTxtToMarkdown();
            picker.SelectedItem = NoteLanguages.Get("TXTToMarkdown");
            if (dialog.IsLoaded)
            {
                UpdateLanguage();
                feedback.Text = "Relatório TXT convertido para Markdown (.md) com títulos, tabelas, blocos de código, indentação e seções recolhíveis.";
            }
        };
        validate.Click += async (_, _) =>
        {
            if (picker.SelectedItem is not NoteLanguage { CanValidate: true } chosen) return;
            var version = EditorTextBox.Document.Version;
            var text = EditorTextBox.Text;
            var indent = IndentSize;
            picker.IsEnabled = apply.IsEnabled = format.IsEnabled = validate.IsEnabled = false;
            feedback.Text = "Verificando sintaxe…";
            try
            {
                await NoteFormatter.FormatAsync(text, chosen.Id, indent, _lifetime.Token);
                if (!dialog.IsLoaded || _lifetime.IsCancellationRequested) return;
                feedback.Text = version == EditorTextBox.Document.Version
                    ? "O parser não encontrou erros de sintaxe. O texto não foi alterado. Esta análise não verifica tipos, imports ou execução."
                    : "O documento mudou durante a análise. Valide novamente.";
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (dialog.IsLoaded) feedback.Text = error.Message; }
            finally
            {
                picker.IsEnabled = apply.IsEnabled = format.IsEnabled = true;
                validate.IsEnabled = (picker.SelectedItem as NoteLanguage)?.CanValidate == true;
            }
        };
        UpdateLanguage();
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.Show();
    }
}
