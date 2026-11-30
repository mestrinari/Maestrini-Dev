using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using HtmlAgilityPack;
using MaestriniDev.Tipografia.Apresentacao.AvalonEdit;
using MaestriniDev.Tipografia.Infraestrutura;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private CancellationTokenSource? _preparacaoLeituraMarkdown;
    private bool PodeLerMarkdown => CatalogoClassificadoresTipografia.Markdown.SuportaLinguagem(SelectedLanguage);

    internal sealed record TituloLeituraMarkdown(string Texto, int Nivel, Paragraph Destino)
    {
        public Thickness Recuo => new((Nivel - 1) * 12, 0, 0, 0);
    }

    private async void MarkdownReading_Click(object sender, RoutedEventArgs e)
    {
        try { await AlternarLeituraMarkdownAsync(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_lifetime.IsCancellationRequested) ShowError("visualizar o Markdown", error); }
    }

    internal Task AlternarLeituraMarkdownAsync() => AlternarLeituraMarkdownAsync((texto, token) =>
        Task.Run(() => PreparadorLeituraMarkdown.Preparar(texto, token), token));

    internal async Task AlternarLeituraMarkdownAsync(Func<string, CancellationToken, Task<HtmlDocument>> preparar)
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
        using var preparacao = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _preparacaoLeituraMarkdown = preparacao;
        MarkdownReadingButton.IsEnabled = false;
        MarkdownReadingButton.Content = "Preparando Markdown…";
        try
        {
            var html = await preparar(texto, preparacao.Token);
            if (!LeituraAindaAtual()) return;

            var perfil = _perfisTipograficos.GetValueOrDefault(linguagem);
            var estilos = perfil is null ? null : EstilosLeituraMarkdown.Criar(perfil);
            var titulos = new List<TituloLeituraMarkdown>();
            var ocorrencias = new Dictionary<string, int>(StringComparer.Ordinal);
            var destinos = new Dictionary<string, Paragraph>(StringComparer.Ordinal);
            var documento = await ClipboardHtml.RenderPreparadoAsync(html, estilos is null ? null :
                (origem, run) => AplicarEstiloLeituraMarkdown(origem, run, estilos), preparacao.Token, RegistrarTitulo, CriarLinkInterno);
            if (!LeituraAindaAtual() || !ReferenceEquals(perfil, _perfisTipograficos.GetValueOrDefault(linguagem))) return;

            MarkdownReadingView.Document = documento;
            MarkdownOutline.ItemsSource = titulos;
            MarkdownOutlinePanel.Visibility = titulos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EditorTextBox.Visibility = Visibility.Collapsed;
            MarkdownReadingView.Visibility = Visibility.Visible;
            MarkdownReadingButton.Content = "Voltar à edição";
            MarkdownReadingView.Focus();

            void RegistrarTitulo(HtmlNode origem, int nivel, Paragraph paragrafo)
            {
                var textoDoTitulo = new TextRange(paragrafo.ContentStart, paragrafo.ContentEnd).Text;
                var rotulo = string.Join(" ", textoDoTitulo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (rotulo.Length == 0) return;
                var numero = ocorrencias.GetValueOrDefault(rotulo) + 1;
                ocorrencias[rotulo] = numero;
                titulos.Add(new(numero == 1 ? rotulo : $"{rotulo} ({numero})", nivel, paragrafo));
                var id = origem.GetAttributeValue("id", string.Empty);
                if (id.Length > 0) destinos.TryAdd(id, paragrafo);
            }

            Span? CriarLinkInterno(HtmlNode origem)
            {
                if (PreparadorLeituraMarkdown.ObterDestinoInterno(origem) is not { } id) return null;

                // O link navega somente para o parágrafo WPF do mesmo documento.
                var link = new Hyperlink { Foreground = Brushes.LightSkyBlue, ToolTip = "Ir ao título neste documento" };
                link.Click += (_, _) =>
                {
                    if (destinos.TryGetValue(id, out var destino)) destino.BringIntoView();
                };
                return link;
            }
        }
        catch (Exception) when (preparacao.IsCancellationRequested) { }
        finally
        {
            _preparacaoLeituraMarkdown = null;
            if (!_lifetime.IsCancellationRequested)
            {
                MarkdownReadingButton.IsEnabled = true;
                if (MarkdownReadingView.Visibility != Visibility.Visible) MarkdownReadingButton.Content = "Ler Markdown";
            }
        }

        bool LeituraAindaAtual() => !preparacao.IsCancellationRequested && versao == EditorTextBox.Document.Version
            && linguagem == SelectedLanguage && !_isRichTextMode;
    }

    private void MarkdownOutline_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MarkdownOutline.SelectedItem is not TituloLeituraMarkdown titulo
            || MarkdownReadingView.Visibility != Visibility.Visible) return;

        titulo.Destino.BringIntoView();
        MarkdownOutline.SelectedIndex = -1;
    }

    private static void AplicarEstiloLeituraMarkdown(HtmlNode origem, Run run, EstilosLeituraMarkdown estilos)
    {
        var cabecalho = false;
        var link = false;
        var codigo = false;
        for (var pai = origem.ParentNode; pai is not null; pai = pai.ParentNode)
        {
            cabecalho |= pai.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
            link |= pai.Name == "a";
            codigo |= pai.Name is "pre" or "code";
        }
        var estilo = estilos.Obter(cabecalho, link, codigo);

        if (estilo.FamiliaFonte is { } nome && nome.IndexOfAny(['/', '\\', '#', ':']) < 0
            && ConversorEstiloWpf.ConverterFamiliaFonte(nome) is { } familia)
            run.FontFamily = familia;
        if (estilo.TamanhoFonte is double tamanho) run.FontSize = tamanho;
        if (ConversorEstiloWpf.ConverterPesoFonte(estilo.PesoFonte) is { } peso) run.FontWeight = peso;
        if (ConversorEstiloWpf.ConverterCor(estilo.CorHex) is { } cor) run.Foreground = cor;
        if (ConversorEstiloWpf.ConverterCor(estilo.CorFundoHex) is { } fundo) run.Background = fundo;
        if (estilo.Italico is bool italico) run.FontStyle = italico ? FontStyles.Italic : FontStyles.Normal;

        if (estilo.Sublinhado.HasValue || estilo.Tachado.HasValue)
        {
            var decoracoes = new TextDecorationCollection();
            if (estilo.Sublinhado == true) decoracoes.Add(TextDecorations.Underline[0]);
            if (estilo.Tachado == true) decoracoes.Add(TextDecorations.Strikethrough[0]);
            decoracoes.Freeze();
            run.TextDecorations = decoracoes;
        }
    }

    private void FecharLeituraMarkdown()
    {
        _preparacaoLeituraMarkdown?.Cancel();
        if (MarkdownReadingView?.Visibility != Visibility.Visible) return;
        MarkdownReadingView.Visibility = Visibility.Collapsed;
        MarkdownReadingView.Document = null;
        MarkdownOutline.ItemsSource = null;
        MarkdownOutlinePanel.Visibility = Visibility.Collapsed;
        EditorTextBox.Visibility = _isRichTextMode ? Visibility.Collapsed : Visibility.Visible;
        MarkdownReadingButton.Content = "Ler Markdown";
    }
}
