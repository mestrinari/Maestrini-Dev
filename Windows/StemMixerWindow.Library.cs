using System.IO;
using System.Windows;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private MaestroSongSummary? _maestroSummary;
    private MaestroSongContext? _maestroContext;
    private MaestroReferenceSheet[] _maestroReferences = [];
    private string? _maestroAudioPath;

    internal void SetMaestroSource(string? path, MusicAnalysisResult? analysis, MaestroSongContext? context = null)
    {
        _maestroAudioPath = path;
        var payload = analysis is null ? null : MusicSessionSummarizer.BuildPayload(analysis);
        _maestroContext = (context ?? new MaestroSongContext(Path.GetFileNameWithoutExtension(path ?? _sessionFileName))) with
            { Harmony = payload?.Harmony ?? context?.Harmony, Analysis = payload ?? context?.Analysis };
        UpdateKaraokeHarmonyCard();
    }

    private MaestroSongContext BuildMaestroContext()
    {
        var context = _maestroContext ?? _maestroSummary?.KnownSong
            ?? new MaestroSongContext(_maestroSummary?.Title ?? Path.GetFileNameWithoutExtension(_sessionFileName), _maestroSummary?.Artist ?? "");
        return context with { Lyrics = _karaokeDoc is null ? context.Lyrics : KaraokeSynchronizer.BuildEditableText(_karaokeDoc),
            Instruments = _rows.Select(r => r.Track.Name).ToArray() };
    }
    private string? _libraryFolder;
    private CancellationTokenSource? _libraryLoad;
    private static string LibrarySettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Panda", "Karaoke", "library-folder.txt");

    private void ApplyMaestroSummary(MaestroSongSummary? summary)
    {
        if (summary is not null) PergunteAoMaestroIa.ValidateSummary(summary);
        _maestroSummary = summary;
        if (summary is not null)
        {
            _maestroContext = summary.KnownSong ?? _maestroContext;
            _maestroReferences = summary.References ?? _maestroReferences;
        }
        MaestroSummaryContent.Visibility = summary is null ? Visibility.Collapsed : Visibility.Visible;
        MaestroSummaryEmpty.Visibility = summary is null ? Visibility.Visible : Visibility.Collapsed;
        MaestroSummaryTitle.Text = summary is null ? "" : string.IsNullOrWhiteSpace(summary.Artist) ? summary.Title : $"{summary.Title} — {summary.Artist}";
        MaestroSummaryOrigin.Text = summary is null ? "" : $"{summary.Model} · {summary.CreatedAt.ToLocalTime():g} · Comentário automático; contexto histórico informado pelo usuário.";
        MaestroSummaryStyle.Text = summary?.Topics.StyleAndAesthetics ?? "";
        MaestroSummaryHistory.Text = summary?.Topics.HistoricalContext ?? "";
        MaestroSummaryTrivia.Text = summary?.Topics.Trivia ?? "";
        MaestroSummaryEvaluation.Text = summary?.Topics.MusicalEvaluation ?? "";
        MaestroSummarySources.Text = string.Join("\n", (summary?.References ?? []).SelectMany(sheet => sheet.Sources.Select(source =>
            $"[{sheet.SongId}:{source.Id}] {source.Title} — {source.UrlOrBibliographicReference} (revisão da ficha: {sheet.Review.Status})")));
        UpdateKaraokeHarmonyCard();
        MarkPackageChanged();
    }

    private void UpdateKaraokeHarmonyCard()
    {
        var context = BuildMaestroContext();
        var harmony = context.Harmony ?? context.Analysis?.Harmony ?? _maestroSummary?.KnownSong?.Harmony;
        if (harmony is null || harmony.Chords.Count == 0)
        {
            KaraokeHarmonyStatus.Text = "A harmonia aparece aqui quando estiver disponível no contexto da música.";
            KaraokeHarmonyText.Text = "Nenhum acorde analisado nesta música.";
            return;
        }
        static string Time(double seconds)
        {
            var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return $"{(int)value.TotalMinutes:00}:{value.Seconds:00}.{value.Milliseconds / 10:00}";
        }
        KaraokeHarmonyStatus.Text = $"Motor: {harmony.PrimaryEngine} · Tom estimado: {harmony.EstimatedKey ?? "não determinado"} · {harmony.Chords.Count} evento(s)";
        KaraokeHarmonyText.Text = string.Join("\n", harmony.Chords.Select(chord =>
            $"{Time(chord.StartSeconds)}–{Time(chord.EndSeconds)}  {chord.Chord}" + (string.IsNullOrWhiteSpace(chord.RomanNumeral) ? "" : $" ({chord.RomanNumeral})")));
    }

    private async Task RestorePandaLibraryAsync()
    {
        try
        {
            if (File.Exists(LibrarySettingsPath))
            {
                _libraryFolder = (await File.ReadAllTextAsync(LibrarySettingsPath)).Trim();
                if (!_closed && !string.IsNullOrWhiteSpace(_libraryFolder)) await RefreshPandaLibraryAsync();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!_closed) PandaLibraryStatusText.Text = $"Escolha novamente a pasta da biblioteca: {error.Message}";
        }
    }

    private async void PandaLibraryFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Escolha a pasta dos arquivos .panda" };
        if (dialog.ShowDialog(this) != true) return;
        _libraryFolder = dialog.FolderName;
        await RefreshPandaLibraryAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LibrarySettingsPath)!);
            await File.WriteAllTextAsync(LibrarySettingsPath, _libraryFolder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_closed) PandaLibraryStatusText.Text += $" Não foi possível lembrar a pasta: {error.Message}";
        }
    }

    private async void PandaLibraryRefresh_Click(object sender, RoutedEventArgs e) => await RefreshPandaLibraryAsync();

    private async Task RefreshPandaLibraryAsync()
    {
        if (string.IsNullOrWhiteSpace(_libraryFolder) || _closed) return;
        _libraryLoad?.Cancel();
        using var request = new CancellationTokenSource();
        _libraryLoad = request;
        var folder = _libraryFolder;
        PandaLibraryFolderText.Text = folder;
        PandaLibraryStatusText.Text = "Listando pacotes…";
        PandaLibraryList.ItemsSource = null;
        try
        {
            var items = await Task.Run(() => PandaPackageLibrary.List(folder, request.Token), request.Token);
            if (_closed || !ReferenceEquals(_libraryLoad, request)) return;
            PandaLibraryList.ItemsSource = items;
            PandaLibraryStatusText.Text = items.Length == 0 ? "Nenhum arquivo .panda nesta pasta." : $"{items.Length} música(s). Duplo clique para carregar.";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!_closed && ReferenceEquals(_libraryLoad, request)) PandaLibraryStatusText.Text = $"Não foi possível listar a pasta: {error.Message}";
        }
        finally { if (ReferenceEquals(_libraryLoad, request)) _libraryLoad = null; }
    }

    private async void PandaLibraryOpen_Click(object sender, RoutedEventArgs e) => await OpenSelectedPandaAsync();
    private async void PandaLibraryList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControlFromEvent(e.OriginalSource as DependencyObject)) await OpenSelectedPandaAsync();
    }

    private bool ItemsControlFromEvent(DependencyObject? source) =>
        source is not null && System.Windows.Controls.ItemsControl.ContainerFromElement(PandaLibraryList, source) is System.Windows.Controls.ListBoxItem;

    private async void MaestroImportReferences_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Fichas de referência (*.json)|*.json", Multiselect = true, Title = "Importar fichas para a base local do Maestro" };
        if (dialog.ShowDialog(this) != true) return;
        if (dialog.FileNames.Length > 100) { MaestroReferencesStatusText.Text = "Importe até 100 fichas por vez."; return; }
        var imported = 0; var errors = new List<string>();
        foreach (var path in dialog.FileNames)
        {
            try { await new MaestroReferenceStore().ImportAsync(path, CancellationToken.None); imported++; }
            catch (Exception error) { errors.Add($"{Path.GetFileName(path)}: {error.Message}"); }
            if (_closed) return;
        }
        MaestroReferencesStatusText.Text = $"{imported} ficha(s) importada(s). Correspondência automática por música e artista.\n" + string.Join("\n", errors.Take(3));
        if (_maestroWindow is not null)
        {
            try { await _maestroWindow.RefreshReferencesAsync(); } catch (Exception error) { MaestroReferencesStatusText.Text += "\n" + error.Message; }
        }
    }

    private async Task OpenSelectedPandaAsync()
    {
        if (PandaLibraryList.SelectedItem is PandaLibraryItem item) await ImportKaraokePackageAsync(item.Path);
        else PandaLibraryStatusText.Text = "Selecione uma música na lista.";
    }
}
