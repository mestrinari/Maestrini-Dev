using System.Windows;
using Markdig;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private static readonly MarkdownPipeline LeituraPipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .Build();

    private bool PodeLerMarkdown => SelectedLanguage is "Markdown" or "TXTToMarkdown";

    private async void MarkdownReading_Click(object sender, RoutedEventArgs e)
    {
        try { await AlternarLeituraMarkdownAsync(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_lifetime.IsCancellationRequested) ShowError("visualizar o Markdown", error); }
    }

    internal async Task AlternarLeituraMarkdownAsync()
    {
        if (MarkdownReadingView.Visibility == Visibility.Visible)
        {
            FecharLeituraMarkdown();
            EditorTextBox.Focus();
            return;
        }
        if (!PodeLerMarkdown || _isRichTextMode || !MarkdownReadingButton.IsEnabled) return;

        var texto = EditorTextBox.Text;
        var versao = EditorTextBox.Document.Version;
        var linguagem = SelectedLanguage;
        MarkdownReadingButton.IsEnabled = false;
        try
        {
            var html = await Task.Run(() => Markdown.ToHtml(texto, LeituraPipeline), _lifetime.Token);
            if (_lifetime.IsCancellationRequested || versao != EditorTextBox.Document.Version
                || linguagem != SelectedLanguage || _isRichTextMode)
                return;

            MarkdownReadingView.Document = ClipboardHtml.Render(html);
            EditorTextBox.Visibility = Visibility.Collapsed;
            MarkdownReadingView.Visibility = Visibility.Visible;
            MarkdownReadingButton.Content = "Voltar à edição";
            MarkdownReadingView.Focus();
        }
        finally
        {
            if (!_lifetime.IsCancellationRequested) MarkdownReadingButton.IsEnabled = true;
        }
    }

    private void FecharLeituraMarkdown()
    {
        if (MarkdownReadingView?.Visibility != Visibility.Visible) return;
        MarkdownReadingView.Visibility = Visibility.Collapsed;
        MarkdownReadingView.Document = null;
        EditorTextBox.Visibility = _isRichTextMode ? Visibility.Collapsed : Visibility.Visible;
        MarkdownReadingButton.Content = "Ler Markdown";
    }
}
