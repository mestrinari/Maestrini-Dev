using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

internal sealed class MaestroSongSummaryWindow : Window
{
    private readonly TextBox _title = new() { MaxLength = 200 };
    private readonly TextBox _artist = new() { MaxLength = 200 };
    private readonly TextBox _context = new() { MaxLength = 3000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 75,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ComboBox _models = new() { MinWidth = 280 };
    private readonly TextBlock _file = new() { Text = "Selecione o arquivo completo da música (WAV, MP3 ou FLAC).", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _choose = new() { Content = "Selecionar música…", Padding = new Thickness(10, 5, 10, 5) };
    private readonly Button _generate = new() { Content = "Gerar resumo", IsEnabled = false, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _refresh = new() { Content = "Refazer análise", IsEnabled = false, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancel = new() { Content = "Cancelar", IsEnabled = false, Padding = new Thickness(10, 5, 10, 5) };
    private readonly TextBlock[] _topics = Enumerable.Range(0, 4).Select(_ => new TextBlock { Text = "Ainda não analisada.", TextWrapping = TextWrapping.Wrap }).ToArray();
    private CancellationTokenSource? _work;
    private readonly CancellationTokenSource _lifetime = new();
    private string? _audioPath;
    private bool _closed;
    private bool _restoring;
    internal MaestroSongSummary? CurrentSummary { get; private set; }
    internal event Action<MaestroSongSummary?>? SummaryChanged;
    internal event Action<MaestroSongContext, MaestroReferenceSheet[]>? ContextChanged;
    private Func<MaestroSongContext>? _knownProvider;
    private MaestroSongContext _known = new("Música");
    private MaestroReferenceSheet[] _references = [];
    private readonly StemMixerSession? _mixSession;
    private readonly Button _importReference = new() { Content = "Importar ficha desta música (JSON)…", Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBlock _referenceText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };

    internal MaestroSongSummaryWindow(MaestroSongSummary? savedSummary = null, Func<MaestroSongContext>? knownProvider = null,
        MaestroReferenceSheet[]? references = null, StemMixerSession? mixSession = null, string? audioPath = null)
    {
        _knownProvider = knownProvider; _mixSession = mixSession;
        _known = knownProvider?.Invoke() ?? savedSummary?.KnownSong ?? new(savedSummary?.Title ?? "Música", savedSummary?.Artist ?? "");
        _references = references ?? savedSummary?.References ?? [];
        _audioPath = File.Exists(audioPath) ? audioPath : null;
        Title = "Panda · Pergunte ao Maestro IA";
        Width = 800; Height = 830; MinWidth = 620; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = "Pergunte ao Maestro IA", FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock
        {
            Text = "O Maestro recebe automaticamente os dados disponíveis da mesa: letra, acordes, identificação e fichas correspondentes. O modelo usa texto e medições; fatos pendentes não são verificados na internet.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        });
        panel.Children.Add(_choose); panel.Children.Add(_file);
        AddField(panel, "Título (confira o nome sugerido pelo arquivo)", _title);
        AddField(panel, "Artista (opcional)", _artist);
        AddField(panel, "Modelo instalado no Ollama", _models);
        AddField(panel, "Contexto conhecido e referências (opcional; até 3000 caracteres)", _context);
        panel.Children.Add(_importReference); panel.Children.Add(_referenceText);
        panel.Children.Add(new TextBlock { Text = "8B prioriza qualidade; 4B reduz o tempo de resposta. Contexto ajustado ao material disponível · temperatura 0,2.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(_generate); actions.Children.Add(_refresh); actions.Children.Add(_cancel); panel.Children.Add(actions);
        panel.Children.Add(_status); panel.Children.Add(_details);
        var headings = new[] { "1. Tipo de música e análise estética", "2. Contexto histórico", "3. Curiosidades", "4. Avaliação musical" };
        for (var i = 0; i < headings.Length; i++)
        {
            var card = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            card.Children.Add(new TextBlock { Text = headings[i], FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
            card.Children.Add(_topics[i]); panel.Children.Add(card);
        }
        _choose.Click += Choose_Click;
        _generate.Click += async (_, _) => await GenerateAsync(false);
        _refresh.Click += async (_, _) => await GenerateAsync(true);
        _cancel.Click += (_, _) => _work?.Cancel();
        _title.TextChanged += (_, _) => IdentityChanged();
        _artist.TextChanged += (_, _) => IdentityChanged();
        _context.TextChanged += (_, _) => InvalidateDisplay();
        _models.SelectionChanged += (_, _) => { InvalidateDisplay(); UpdateButtons(); };
        _importReference.Click += ImportReference_Click;
        FillKnownFields();
        if (savedSummary is not null) DisplaySummary(savedSummary, "Resumo carregado do pacote, sem consultar o Ollama.");
        Loaded += async (_, _) =>
        {
            try { await RefreshReferencesAsync(); } catch (Exception error) { if (!_closed) _referenceText.Text = error.Message; }
            if (!_closed && CurrentSummary is null) await LoadModelsAsync();
        };
    }

    private static void AddField(Panel panel, string label, UIElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 4) });
        panel.Children.Add(control);
    }

    private void UpdateButtons()
    {
        var ready = !_closed && _work is null && (_audioPath is not null || _mixSession is not null) && _models.SelectedItem is MaestroModel && !string.IsNullOrWhiteSpace(_title.Text);
        _generate.IsEnabled = _refresh.IsEnabled = ready;
    }

    private void IdentityChanged()
    {
        if (_restoring || _work is not null) return;
        _known = _known with { SongId = null, Composers = null, Album = null };
        _references = []; InvalidateDisplay(); UpdateButtons();
    }

    private MaestroSongContext CurrentContext()
    {
        var current = _knownProvider?.Invoke() ?? _known;
        return current with { Title = _title.Text.Trim(), Artist = _artist.Text.Trim(), SongId = _known.SongId,
            Composers = _known.Composers, Album = _known.Album };
    }

    private void FillKnownFields()
    {
        _restoring = true;
        try
        {
            _title.Text = _known.Title; _artist.Text = _known.Artist;
            _file.Text = _audioPath ?? "Áudio da mesa atual: será preparado automaticamente para a análise.";
        }
        finally { _restoring = false; }
    }

    internal async Task RefreshReferencesAsync()
    {
        var sheets = await new MaestroReferenceStore().ReadAllAsync(_lifetime.Token);
        if (_closed) return;
        _references = MaestroReferenceStore.Match(_references.Concat(sheets).GroupBy(s => s.SongId).Select(g => g.Last()), CurrentContext());
        _known = MaestroReferenceStore.Enrich(CurrentContext(), _references);
        FillKnownFields();
        _referenceText.Text = $"Autores na ficha: {string.Join(", ", _known.Composers ?? [])}. Álbum: {_known.Album ?? "não informado"}.\n" +
            $"Dados disponíveis: {(_known.Lyrics?.Length ?? 0)} caracteres de letra; {_known.Harmony?.Chords.Count ?? 0} eventos de acordes.\n" +
            (_references.Length == 0 ? "Nenhuma ficha com correspondência única. Importe a ficha desta música para vinculá-la." :
            string.Join("\n", _references.SelectMany(s => s.Sources.Select(source => $"[{s.SongId}:{source.Id}] {source.Title} — {source.UrlOrBibliographicReference}"))) +
            $"\nFatos pendentes: {_references.Sum(s => s.Facts.Count(f => f.ReviewStatus == "pendente"))}. Fontes registradas; não verificadas automaticamente.");
        ContextChanged?.Invoke(_known, _references);
        UpdateButtons();
    }

    private async void ImportReference_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Ficha de referência (*.json)|*.json", Title = "Importar e vincular a ficha da música atual" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var sheet = await new MaestroReferenceStore().ImportAsync(dialog.FileName, _lifetime.Token);
            if (_closed) return;
            InvalidateDisplay();
            _known = CurrentContext() with { SongId = sheet.SongId, Title = sheet.Work.Title, Artist = sheet.Recording.Artist,
                Composers = sheet.Work.Composers, Album = sheet.Recording.Album };
            _references = [sheet]; FillKnownFields(); await RefreshReferencesAsync();
        }
        catch (Exception error) { if (!_closed) _referenceText.Text = $"Não foi possível importar a ficha: {error.Message}"; }
    }

    private void InvalidateDisplay()
    {
        if (_work is not null || _restoring) return;
        if (CurrentSummary is not null)
        {
            CurrentSummary = null;
            SummaryChanged?.Invoke(null);
        }
        foreach (var topic in _topics) topic.Text = "Gere o resumo para estes dados.";
        _details.Text = "";
    }

    private async Task LoadModelsAsync()
    {
        try
        {
            _status.Text = "Consultando os modelos instalados no Ollama…";
            var models = await PergunteAoMaestroIa.ListModelsAsync(_lifetime.Token);
            if (_closed) return;
            _models.ItemsSource = models;
            _models.SelectedItem = PergunteAoMaestroIa.ChooseModel(models, Environment.GetEnvironmentVariable("MAESTRINI_MAESTRO_MODEL"));
            _status.Text = "Modelo selecionado. Escolha a gravação completa e gere os quatro tópicos.";
            UpdateButtons();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closed) _status.Text = $"Ollama indisponível: {error.Message}"; }
    }

    private async void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Música completa (*.wav;*.mp3;*.flac)|*.wav;*.mp3;*.flac", Title = "Selecione a música completa, antes da separação em instrumentos" };
        if (dialog.ShowDialog(this) != true) return;
        _audioPath = dialog.FileName; _file.Text = dialog.FileName;
        _knownProvider = null; _known = new(Path.GetFileNameWithoutExtension(dialog.FileName)); _references = [];
        _title.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        _artist.Clear(); _context.Clear();
        InvalidateDisplay(); UpdateButtons();
        try { await RefreshReferencesAsync(); } catch (Exception error) { if (!_closed) _referenceText.Text = error.Message; }
        if (_models.Items.Count == 0) await LoadModelsAsync();
    }

    private async Task GenerateAsync(bool refresh)
    {
        if (_work is not null || _models.SelectedItem is not MaestroModel model) return;
        try { await RefreshReferencesAsync(); } catch (Exception error) { _status.Text = error.Message; return; }
        using var work = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _work = work;
        string? temporaryAudio = null;
        _choose.IsEnabled = _title.IsEnabled = _artist.IsEnabled = _context.IsEnabled = _models.IsEnabled = false;
        _importReference.IsEnabled = false;
        _cancel.IsEnabled = true; UpdateButtons();
        try
        {
            var audioPath = _audioPath;
            if (!File.Exists(audioPath))
            {
                if (_mixSession is null) throw new InvalidOperationException("Nenhum áudio disponível para analisar.");
                temporaryAudio = Path.Combine(Path.GetTempPath(), $"panda-maestro-{Guid.NewGuid():N}.wav");
                _status.Text = "Preparando automaticamente o áudio da mesa…";
                var mix = _mixSession with { Tracks = _mixSession.Tracks.Select(t => t with { Muted = false, Solo = false }).ToArray() };
                await Task.Run(() => StemMixdown.Export(mix, temporaryAudio, work.Token), work.Token);
                audioPath = temporaryAudio;
            }
            var input = new MaestroSongInput(audioPath!, _title.Text.Trim(), _artist.Text.Trim(), _context.Text.Trim(), CurrentContext(), _references);
            var progress = new Progress<string>(value => { if (!_closed && ReferenceEquals(_work, work)) _status.Text = value; });
            var (result, cached) = await PergunteAoMaestroIa.SummarizeAsync(input, model, refresh, progress, work.Token);
            if (_closed) return;
            DisplaySummary(result, cached ? "Resumo salvo carregado. Nenhuma nova geração foi necessária." : "Quatro tópicos gerados. Exporte o pacote Panda para levá-los com a música.");
            SummaryChanged?.Invoke(result);
        }
        catch (OperationCanceledException) { if (!_closed) _status.Text = "Análise cancelada."; }
        catch (Exception error) { if (!_closed) _status.Text = $"Não foi possível gerar o resumo: {error.Message}"; }
        finally
        {
            if (temporaryAudio is not null)
            {
                try { File.Delete(temporaryAudio); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            _work = null;
            if (!_closed)
            {
                _choose.IsEnabled = _title.IsEnabled = _artist.IsEnabled = _context.IsEnabled = _models.IsEnabled = true;
                _importReference.IsEnabled = true;
                _cancel.IsEnabled = false; UpdateButtons();
            }
        }
    }

    private void DisplaySummary(MaestroSongSummary result, string status)
    {
        PergunteAoMaestroIa.ValidateSummary(result);
        _restoring = true;
        try
        {
            _title.Text = result.Title; _artist.Text = result.Artist; _context.Text = result.SourceContext;
            var values = new[] { result.Topics.StyleAndAesthetics, result.Topics.HistoricalContext, result.Topics.Trivia, result.Topics.MusicalEvaluation };
            for (var i = 0; i < values.Length; i++) _topics[i].Text = values[i];
            CurrentSummary = result;
            _status.Text = status;
            _details.Text = $"{result.Model} · {result.CreatedAt.ToLocalTime():g} · {result.Audio.DurationSeconds:0.0} s · " +
                $"pico {result.Audio.PeakDbfs:0.0} dBFS · RMS {result.Audio.RmsDbfs:0.0} dBFS";
        }
        finally { _restoring = false; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true; _lifetime.Cancel(); _lifetime.Dispose();
        base.OnClosed(e);
    }
}
