using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed partial class ReviewedLeadSheetWindow : Window
{
    private readonly Func<string, string, ReviewedLeadSheetSource> _source;
    private readonly Action<ReviewedLeadSheetOptions> _save;
    private readonly TextBox _title = new() { Width = 235 }, _author = new() { Width = 180 }, _bpm = new() { Width = 65 }, _origin = new() { Width = 65 };
    private readonly ComboBox _voice = new() { Width = 160, DisplayMemberPath = "Value", SelectedValuePath = "Key" }, _harmony = new() { Width = 170, DisplayMemberPath = "Value", SelectedValuePath = "Key" };
    private readonly ComboBox _meter = new() { Width = 75, ItemsSource = new[] { "4/4", "3/4", "2/4", "6/8", "5/4", "7/8", "12/8" } };
    private readonly ComboBox _grid = new() { Width = 145, ItemsSource = new[] { "Semínima 1/4", "Colcheia 1/8", "Semicolcheia 1/16", "Fusa 1/32", "Colcheia tercinada" } };
    private readonly ComboBox _bars = new() { Width = 55, ItemsSource = new[] { 1, 2, 3, 4 } };
    private bool _timingManual;
    private readonly CheckBox _detailed = new() { Content = "Prévia detalhada (preserva os originais)" };
    private readonly CheckBox _flats = new() { Content = "Preferir bemóis" };
    private readonly Button _generate = new() { Content = "Atualizar prévias" }, _export = new() { Content = "Exportar PDF da aba", IsEnabled = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TabControl _tabs = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl[] _hosts = [new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch }, new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch }];
    private readonly WebView2?[] _views = new WebView2?[2];
    private readonly Task?[] _viewInit = new Task?[2];
    private byte[]? _score, _lyrics;
    private string? _folder;
    private bool _busy, _closed, _refreshPending;
    private int _generation;
    private const string Origin = "https://panda-reviewed-score.invalid/";
    internal ReviewedLeadSheetWindow(ReviewedLeadSheetOptions options, IReadOnlyDictionary<string, string> voices, IReadOnlyDictionary<string, string> harmony,
        Func<string, string, ReviewedLeadSheetSource> source, Action<ReviewedLeadSheetOptions> save)
    {
        _source = source; _save = save; _timingManual = options.TimingManual; _downbeatId = options.DownbeatAnchorId; _downbeatSeconds = options.DownbeatAnchorSeconds; _detailed.IsChecked = options.DetailedTiming != false; Title = "Partitura vocal · Real Book e letra com acordes"; Width = 1120; Height = Math.Min(1000, SystemParameters.WorkArea.Height * 0.9); MinWidth = 820; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        var root = new DockPanel { Margin = new Thickness(12) }; Content = root;
        var controls = new WrapPanel(); DockPanel.SetDock(controls, Dock.Top); root.Children.Add(controls);
        void Field(string label, FrameworkElement input) { controls.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) }); controls.Children.Add(input); }
        _title.Text = options.Title; _author.Text = options.Author; _bpm.Text = options.Bpm.ToString("0.###", CultureInfo.InvariantCulture); _origin.Text = options.OriginSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        _meter.SelectedItem = $"{options.Numerator}/{options.Denominator}"; if (_meter.SelectedIndex < 0) _meter.SelectedIndex = 0;
        _grid.SelectedIndex = Array.IndexOf(new[] { 4, 8, 16, 32, 12 }, options.Subdivision); if (_grid.SelectedIndex < 0) _grid.SelectedIndex = 2;
        _bars.SelectedItem = options.BarsPerSystem; _flats.IsChecked = options.PreferFlats;
        _voice.ItemsSource = voices.ToArray(); _voice.SelectedValue = options.VoiceTrackId; if (_voice.SelectedIndex < 0) _voice.SelectedIndex = 0;
        _harmony.ItemsSource = harmony.ToArray(); _harmony.SelectedValue = options.ChordTrackId; if (_harmony.SelectedIndex < 0) _harmony.SelectedIndex = 0;
        Field("Título", _title); Field("Autor / artista", _author); Field("Voz", _voice); Field("Acordes", _harmony);
        Field("BPM (semínima)", _bpm); Field("Compasso", _meter); Field("Grade", _grid); Field("Início (s)", _origin); Field("Compassos / linha", _bars); controls.Children.Add(_flats); controls.Children.Add(_detailed);
        controls.Children.Add(_generate); controls.Children.Add(_export);
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        _tabs.Items.Add(new TabItem { Header = "Real Book · pauta vocal", Content = _hosts[0] });
        _tabs.Items.Add(new TabItem { Header = "Letra + acordes · tempo", Content = _hosts[1] }); root.Children.Add(_tabs);
        _generate.Click += async (_, _) => await GenerateAsync();
        _export.Click += (_, _) => ExportSelected();
        _tabs.SelectionChanged += async (_, e) => { if (ReferenceEquals(e.Source, _tabs)) { _export.IsEnabled = SelectedPdf is not null; await ShowPreviewAsync(); } };
        foreach (var box in new[] { _title, _author, _bpm, _origin }) box.TextChanged += (_, _) => InvalidatePreview();
        foreach (var box in new[] { _voice, _harmony, _meter, _grid, _bars }) box.SelectionChanged += (_, _) => InvalidatePreview();
        _detailed.Click += (_, _) => InvalidatePreview();
        _bpm.TextChanged += (_, _) => _timingManual = true; _origin.TextChanged += (_, _) => _timingManual = true;
        _flats.Click += (_, _) => InvalidatePreview();
        Loaded += async (_, _) => await GenerateAsync();
        Closed += (_, _) => { _closed = true; _playbackTimer.Stop(); foreach (var view in _views) view?.Dispose(); if (_folder is not null && Path.GetFileName(_folder).StartsWith("panda-lead-sheet-", StringComparison.Ordinal)) { try { Directory.Delete(_folder, true); } catch (IOException) { } } };
        NumericFieldKeyboard.SetStep(_bpm,1); NumericFieldKeyboard.SetStep(_origin,0.01);
        ResizeDeferral.Attach(this);
    }
    internal void ApplyDetectedTiming(double bpm, double origin, bool force = false)
    {
        if (_timingManual && !force) return;
        _changingArrangement = true;
        try { _downbeatId = null; _downbeatSeconds = null; _bpm.Text = bpm.ToString("0.###", CultureInfo.InvariantCulture); _origin.Text = origin.ToString("0.###", CultureInfo.InvariantCulture); }
        finally { _changingArrangement = false; }
        _timingManual = false; InvalidatePreview();
    }
    internal void ConfigureDetectedTiming(Func<(double Bpm, double Origin)?> detect)
    {
        var button = new Button { Content = "Usar BPM / início analisados" };
        ((WrapPanel)((DockPanel)Content).Children[0]).Children.Add(button);
        button.Click += async (_, _) => { if (detect() is { } grid) { ApplyDetectedTiming(grid.Bpm, grid.Origin, true); await GenerateAsync(); } else _status.Text = "Analise o ritmo de uma trilha para obter BPM e início."; };
    }
    internal void ConfigureReviewShortcuts(Action<string> open)
    {
        var controls = (WrapPanel)((DockPanel)Content).Children[0];
        var voice = new Button { Content = "Revisar voz / letra…" }; var chords = new Button { Content = "Revisar acordes…" };
        controls.Children.Add(voice); controls.Children.Add(chords);
        voice.Click += (_, _) => open((string?)_voice.SelectedValue ?? "");
        chords.Click += (_, _) => open((string?)_harmony.SelectedValue ?? "master");
    }
    internal string? VoiceTrackId => _voice.SelectedValue as string;
    private byte[]? SelectedPdf => _tabs.SelectedIndex == 1 ? _lyrics : _score;
    private void InvalidatePreview() { if (_changingArrangement) return; InvalidateSimplification(); _generation++; _score = _lyrics = null; _export.IsEnabled = false; foreach (var host in _hosts) host.Opacity = 0.4; _status.Text = "Ajustes alterados. Atualize a prévia para gerar a partir dos eventos revisados. Confirme BPM, compasso e grade."; }
    private ReviewedLeadSheetOptions ReadOptions()
    {
        if (!double.TryParse(_bpm.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm)
            || !double.TryParse(_origin.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var origin)) throw new FormatException("Informe BPM e início da grade válidos.");
        if (!double.IsFinite(bpm) || bpm < 20 || bpm > 400) throw new FormatException("Informe um BPM entre 20 e 400.");
        var meter = ((string)_meter.SelectedItem).Split('/');
        var options = new ReviewedLeadSheetOptions(_title.Text.Trim(), _author.Text.Trim(), bpm, int.Parse(meter[0]), int.Parse(meter[1]), new[] { 4, 8, 16, 32, 12 }[_grid.SelectedIndex], origin,
            (int)(_bars.SelectedItem ?? 4), _flats.IsChecked == true, (string?)_voice.SelectedValue ?? "", (string?)_harmony.SelectedValue ?? "master", _timingManual, _detailed.IsChecked == true, _arrangement is not null && !_showOriginal, _downbeatSeconds, _downbeatId);
        var resolved = ResolveAnchor(options, _source(options.VoiceTrackId, options.ChordTrackId));
        if (_downbeatId is not null && Math.Abs(origin-resolved.OriginSeconds)>0.0000001)
        {
            _changingArrangement=true;try{_origin.Text=resolved.OriginSeconds.ToString("0.######",CultureInfo.InvariantCulture);}finally{_changingArrangement=false;}
        }
        return resolved;
    }
    internal ReviewedLeadSheet BuildCurrent() { var options = ReadOptions(); return ReviewedLeadSheetBuilder.BuildPreview(NotationSource(options), options); }
    internal void ExportForValidation(string scorePath, string lyricsPath)
    { var sheet = BuildCurrent(); File.WriteAllBytes(scorePath, SheetMusicPdfExporter.ExportReviewedLeadSheet(sheet)); File.WriteAllBytes(lyricsPath, SheetMusicPdfExporter.ExportReviewedLyrics(ReviewedLeadSheetBuilder.BuildLyrics(NotationSource(sheet.Options),sheet.Options))); if (_arrangement is null || _arrangementApplied) _save(sheet.Options); }
    internal Task RefreshSessionPreviewAsync()
    {
        if (!IsLoaded || _closed) return Task.CompletedTask;
        if (_busy) { _refreshPending = true; return Task.CompletedTask; }
        return GenerateAsync();
    }
    private async Task GenerateAsync()
    {
        if (_busy || _closed) return; _busy = true; _generate.IsEnabled = false; var generation = ++_generation;
        _score = _lyrics = null; _export.IsEnabled = false; foreach (var host in _hosts) host.Opacity = 0.4;
        try
        {
            var options = ReadOptions(); var source = NotationSource(options);
            if (_arrangement is null && options.SimplifiedNotation) options = options with { SimplifiedNotation = false, DetailedTiming = true };
            _playbackOptions = options; _playbackSources = source.Events.ToDictionary(e => e.Id);
            _status.Text = "Gerando pauta vocal e letra com acordes de forma independente…";
            var result = await Task.Run(() =>
            {
                var pages = new[] { new List<string>(), new List<string>() }; var hits = new[] { new List<LeadPreviewHit>(), new List<LeadPreviewHit>() };
                byte[]? score = null, lyrics = null; var warnings = source.Warnings.ToList();
                try { var sheet = ReviewedLeadSheetBuilder.BuildPreview(source, options); score = SheetMusicPdfExporter.ExportReviewedLeadSheet(sheet, pages[0], hits[0]); warnings.AddRange(sheet.Warnings); }
                catch (FormatException e) { warnings.Add("Pauta vocal: " + e.Message); }
                try { var sheet = ReviewedLeadSheetBuilder.BuildLyrics(source, options); lyrics = SheetMusicPdfExporter.ExportReviewedLyrics(sheet, pages[1], hits[1]); }
                catch (FormatException e) { warnings.Add("Letra com acordes: " + e.Message); }
                return (score, lyrics, warnings, pages, hits);
            });
            if (_closed || generation != _generation) return;
            _score = result.score; _lyrics = result.lyrics; _previewPages = result.pages; _previewHits = result.hits; if (_arrangement is null || _arrangementApplied) _save(options);
            _status.Text = $"{source.Events.Count(e => e.Reviewed && e.Kind == "note")} nota(s), {source.Events.Count(e => e.Reviewed && (e.Kind == "word" || !string.IsNullOrWhiteSpace(e.LyricText)))} trecho(s) de letra e {source.Events.Count(e => e.Reviewed && e.Kind == "chord")} acorde(s) revisados. " + string.Join(" ", result.warnings.Distinct());
            if (_score is null && _lyrics is not null) _tabs.SelectedIndex = 1;
            _export.IsEnabled = SelectedPdf is not null; await ShowPreviewAsync();
        }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            _busy = false; UpdateSimplificationState();
            if (!_closed) _generate.IsEnabled = true;
            if (_refreshPending && !_closed) { _refreshPending = false; _ = Dispatcher.BeginInvoke(new Action(async () => await GenerateAsync())); }
        }
    }
    private async Task ShowPreviewAsync()
    {
        if (_closed || !IsLoaded || SelectedPdf is not { } pdf) return;
        var index = _tabs.SelectedIndex; var generation = _generation;
        try
        {
            _folder ??= Directory.CreateTempSubdirectory("panda-lead-sheet-").FullName;
            var view = _views[index] ??= new WebView2 { CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "LeadSheetWebView") } };
            _hosts[index].Content ??= view;
            await (_viewInit[index] ??= InitializeViewAsync(view));
            if (_closed || generation != _generation) return;
            var name = $"preview-{generation}-{index}.html"; await File.WriteAllTextAsync(Path.Combine(_folder,name),LeadSheetInteractivePreview.Html(_previewPages[index],_previewHits[index],generation,_playbackSources,_playbackOptions,_scoreSelection));
            if (_closed || generation != _generation) return;
            _hosts[index].Opacity = 1; view.CoreWebView2.Navigate(Origin + name);
        }
        catch (Exception error) { if (!_closed) _status.Text += " Prévia indisponível: " + error.Message + " O botão Exportar continua disponível."; }
    }
    private async Task InitializeViewAsync(WebView2 view)
    {
        await view.EnsureCoreWebView2Async(); if (_closed) return;
        view.CoreWebView2.SetVirtualHostNameToFolderMapping("panda-reviewed-score.invalid", _folder!, CoreWebView2HostResourceAccessKind.DenyCors);
        view.CoreWebView2.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
        view.CoreWebView2.WebMessageReceived += (_, e) => HandlePreviewClick(view,e);
        view.CoreWebView2.NavigationCompleted += (_,_) => { _lastPlaybackMessage=""; UpdatePlayback(); };
        view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
    }
    private void ExportSelected()
    {
        if (SelectedPdf is not { } pdf) return;
        var dialog = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", DefaultExt = ".pdf", FileName = _tabs.SelectedIndex == 1 ? "letra-com-acordes.pdf" : "partitura-vocal.pdf" };
        if (dialog.ShowDialog(this) == true) { try { File.WriteAllBytes(dialog.FileName, pdf); _status.Text = "PDF exportado com o mesmo conteúdo da prévia."; } catch (Exception error) { _status.Text = error.Message; } }
    }
}
