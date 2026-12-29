using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    // Each tab keeps a complete session controller, including its own mixer and analysis state.
    private StemMixerWindow? _sessionHost;
    private TabControl? _sessionTabs;
    private TabItem? _sessionTab;
    private TextBlock? _sessionTabTitle;
    private string? _sessionWindowTitle;
    private readonly List<StemMixerWindow> _hostedSessions = [];
    private Task? _sessionStartTask;
    private StemMixerSession? _initialSession;
    private TextBox? _audioLink;
    private CheckBox? _analyzeAfterDownload;
    private ComboBox? _separationModel;
    private string SelectedSeparationModel => _separationModel?.SelectedItem as string ?? "htdemucs_6s";
    private WrapPanel? _workspaceActions;
    private TextBlock? _workspaceStatus;
    private Button? _workspaceCancel;
    private CancellationTokenSource? _workspaceCancellation;
    private Task? _workspaceTask;
    private Window DialogOwner => _sessionHost ?? this;
    internal bool IsEmbeddedSession => _sessionHost is not null;
    private StemMixerWindow ActiveSession => _sessionTabs?.SelectedItem is TabItem { Tag: StemMixerWindow session } ? session : this;

    internal void ShowActiveKaraokePanel() => ActiveSession.ShowKaraokePanel();

    internal static async Task OpenInWorkspaceAsync(StemMixerWindow session)
    {
        await KaraokeWindow.EnsureEditorWorkspaceAsync();
        var host = Application.Current.Windows.OfType<StemMixerWindow>()
            .Where(window => window.IsVisible && !window.IsEmbeddedSession && !window._closing)
            .OrderByDescending(window => window.IsActive).FirstOrDefault();
        if (host is null) { session.Owner = null; session.Show(); return; }
        host.InitializeSessionWorkspace();
        await host.AddSessionTabAsync(session, session._initialSession, CancellationToken.None);
        if (host.WindowState == WindowState.Minimized) host.WindowState = WindowState.Normal;
        host.Activate();
    }

    private Task StartSessionAsync(StemMixerSession? initial) => _sessionStartTask ??= StartSessionCoreAsync(initial);
    private async Task StartSessionCoreAsync(StemMixerSession? initial)
    {
        await RestorePandaLibraryAsync();
        await FinishPackageInitializationAsync(initial);
    }

    private void InitializeSessionWorkspace()
    {
        if (_sessionTabs is not null || _sessionHost is not null) return;
        Content = null;
        var layout = new DockPanel();
        var toolbar = new StackPanel { Margin = new Thickness(16, 8, 16, 0) };
        DockPanel.SetDock(toolbar, Dock.Top); layout.Children.Add(toolbar);
        _workspaceActions = new WrapPanel(); toolbar.Children.Add(_workspaceActions);
        void Action(string title, RoutedEventHandler handler)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 0, 6, 4) };
            button.Click += handler; _workspaceActions.Children.Add(button);
        }
        Action("Nova sessão", async (_, _) => await RunWorkspaceAsync(async token => await AddSessionTabAsync(new KaraokeWindow(), null, token)));
        Action("Abrir WAV / Panda em nova aba…", (_, _) => ChooseWorkspaceWav(false));
        Action("Importar trilha…", (_, _) => ChooseWorkspaceWav(true));
        _separationModel = new ComboBox { ItemsSource = new[] { "htdemucs_6s", "htdemucs", "htdemucs_ft" }, SelectedIndex = 0, Width = 145, Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Modelo da separação local e por link. 6s: seis instrumentos; htdemucs e ft: voz, bateria, baixo e outros. ft executa quatro modelos e demora mais." };
        System.Windows.Automation.AutomationProperties.SetName(_separationModel, "Modelo Demucs");
        _workspaceActions.Children.Add(_separationModel);
        Action("Separar WAV…", (_, _) => ChooseWavToSeparate());
        _workspaceActions.Children.Add(new TextBlock { Text = "Link:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 4) });
        _audioLink = new TextBox { Width = 240, Margin = new Thickness(6, 0, 6, 4), ToolTip = "Link HTTP/HTTPS do áudio", VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(_audioLink, "Link do áudio");
        _workspaceActions.Children.Add(_audioLink);
        _audioLink.KeyDown += (_, e) => { if (e.Key == Key.Enter && _workspaceCancellation is null) { e.Handled = true; StartDownloadAndSeparate(); } };
        Action("Baixar e separar", (_, _) => StartDownloadAndSeparate());
        Action("Fila de downloads…", (_, _) => ShowDownloadQueue());
        _analyzeAfterDownload = new CheckBox { Content = "Analisar tudo após separar", IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
        _workspaceActions.Children.Add(_analyzeAfterDownload);
        _workspaceCancel = new Button { Content = "Cancelar", Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left };
        _workspaceCancel.Click += (_, _) => _workspaceCancellation?.Cancel(); toolbar.Children.Add(_workspaceCancel);
        _workspaceStatus = new TextBlock { TextWrapping = TextWrapping.Wrap }; toolbar.Children.Add(_workspaceStatus);
        _sessionTabs = new TabControl { Margin = new Thickness(8, 0, 8, 8) };
        _sessionTabs.SelectionChanged += async (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _sessionTabs)) return;
            foreach (var removed in e.RemovedItems.OfType<TabItem>())
                if (removed.Tag is StemMixerWindow previous)
                {
                    if (previous._closed || previous._closing) continue;
                    await previous.ChangePlaybackAsync(null);
                    if (previous._vocalMonitor.IsRunning) previous.KaraokeMicToggle_Click(previous, new RoutedEventArgs());
                }
            CommandManager.InvalidateRequerySuggested();
            Title = ActiveSession._sessionWindowTitle ?? ActiveSession.Title;
        };
        layout.Children.Add(_sessionTabs); Content = layout;
        AddSessionTab(this);
    }

    private void AddSessionTab(StemMixerWindow session)
    {
        var tab = new TabItem { Tag = session, Content = session.SessionView };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        session._sessionTab = tab; session._sessionTabTitle = title;
        var header = new StackPanel { Orientation = Orientation.Horizontal }; header.Children.Add(title);
        // The first controller owns the workspace and remains available until the window closes.
        if (!ReferenceEquals(session, this))
        {
            var close = new Button { Content = "×", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Fechar sessão" };
            close.Click += async (_, e) =>
            {
                e.Handled = true;
                if (_workspaceCancellation is not null) return;
                if (session._packageDirty && MessageBox.Show(this, "Fechar esta sessão e descartar as alterações ainda não salvas?", "Fechar sessão", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                close.IsEnabled = false;
                if (await session.RequestCloseAsync()) { _sessionTabs!.Items.Remove(tab); tab.Content = null; _hostedSessions.Remove(session); }
                else close.IsEnabled = true;
            };
            header.Children.Add(close);
        }
        tab.Header = header; session.UpdateSessionTabTitle();
        _sessionTabs!.Items.Add(tab); _sessionTabs.SelectedItem = tab;
    }

    private async Task AddSessionTabAsync(StemMixerWindow session, StemMixerSession? initial, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (_sessionTabs!.Items.Count + _unavailableWorkspaceTabs.Count >= 64) throw new InvalidOperationException("A mesa suporta até 64 abas abertas.");
            session._sessionHost = this;
            session.Owner = null;
            session.Content = null;
            // Routed edits belong to SessionView; Ctrl+S on the host targets the active controller.
            _hostedSessions.Add(session);
            AddSessionTab(session);
            await session.StartSessionAsync(initial ?? session._initialSession);
        }
        catch
        {
            _hostedSessions.Remove(session);
            await session.RequestCloseAsync();
            if (session._sessionTab is { } tab) { _sessionTabs!.Items.Remove(tab); tab.Content = null; }
            throw;
        }
    }

    private void UpdateSessionTabTitle()
    {
        _sessionWindowTitle = Title;
        if (_sessionTabTitle is null) return;
        var name = _packagePath is not null ? Path.GetFileName(_packagePath) :
            _maestroContext?.Title ?? (_rows.Length == 1 ? _rows[0].Track.Name : "Sessão");
        _sessionTabTitle.Text = name + (_packageDirty ? " *" : "");
        if (_sessionTab is not null) _sessionTab.ToolTip = Title;
        if (_sessionHost is { } host && ReferenceEquals(host.ActiveSession, this)) host.Title = Title;
    }

    private void ChooseWorkspaceWav(bool append)
    {
        var dialog = new OpenFileDialog { Filter = append ? "Áudio WAV (*.wav)|*.wav" :
            "Áudio ou sessão (*.wav;*.panda;*.zip;*.pandamix)|*.wav;*.panda;*.zip;*.pandamix|Áudio WAV (*.wav)|*.wav|Pacote Panda (*.panda;*.zip)|*.panda;*.zip|Sessão da mesa (*.pandamix)|*.pandamix", Multiselect = append };
        if (dialog.ShowDialog(this) != true) return;
        var target = ActiveSession;
        _ = RunWorkspaceAsync(token => append ? target.AppendWavTracksAsync(dialog.FileNames, token) : OpenAudioSessionAsync(dialog.FileName, token));
    }

    private async Task OpenAudioSessionAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".wav" or ".panda" or ".zip" or ".pandamix"))
            throw new InvalidDataException("Escolha um WAV, .panda, .zip ou .pandamix.");
        var initial = extension switch
        {
            ".panda" or ".zip" => await KaraokePackageImporter.ImportAsync(path,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Karaoke", "Pacotes"), token),
            ".pandamix" => await StemMixerSession.LoadAsync(path, token: token),
            _ => CreateWavSession([path])
        };
        token.ThrowIfCancellationRequested();
        await AddSessionTabAsync(new KaraokeWindow(initial), initial, token);
    }

    private static StemMixerSession CreateWavSession(IEnumerable<string> paths)
    {
        var files = paths.ToArray();
        using var mixer = new StemMixer(files.Select(path => new StemMixTrack(Path.GetFileNameWithoutExtension(path), path, true)));
        return mixer.CaptureSession(0, true, 200, "default") with
        { MaestroContext = new MaestroSongContext(files.Length == 1 ? Path.GetFileNameWithoutExtension(files[0]) : "Sessão") };
    }

    private async void DeleteTrack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrackRow row }) return;
        try { await DeleteTrackAsync(row.Track.Id); }
        catch (Exception error) { KaraokeStatusText.Text = error.Message; }
    }
    private async Task DeleteTrackAsync(string id)
    {
        if (!CanChangeAnalysis || _packageLoading || _packageSaving || _mixdownCancellation is not null || _karaokeTask is { IsCompleted: false } || _maestroWindow?.IsBusy == true)
            throw new InvalidOperationException("Aguarde o processamento antes de excluir a trilha.");
        var index = Array.FindIndex(_rows, r => r.Track.Id == id); if (index < 0) return;
        foreach (var editor in _eventEditors.Values.ToArray()) await editor.StopWorkAsync();
        var undo = CaptureMusicEdit();
        var state = CapturePackageSession() with
        {
            KaraokeVocalsTrack = _vocalsTrackIndex == index || _vocalsTrackIndex < 0 ? null : _vocalsTrackIndex - (_vocalsTrackIndex > index ? 1 : 0),
            PlaybackLyrics = _vocalsTrackIndex == index ? null : _playbackLyrics,
            KaraokeOffsetMs = _karaokeOffsetMs, MaestroContext = BuildMaestroContext(), MaestroSummary = _maestroSummary,
            MaestroReferences = _maestroReferences, PackagePath = _packagePath, LyricsDraft = KaraokeEditorBox.Text,
        };
        state = state with { Tracks = state.Tracks.Where((_, i) => i != index).ToArray(), Loop = null, RepeatLoop = false, LoopEndsAtMixEnd = false, Export = state.ExportSettings with { ExportLoop = false } };
        state.InstrumentAnalyses.Remove(id); state.InstrumentHistory.Remove(id); state.Review.Tracks.Remove(id); state.Review.Drafts.Remove(id); state.Review.Revisions.Remove(id);
        if (index == _vocalsTrackIndex && state.Review.Tracks.TryGetValue(MasterReviewId, out var sourceHarmony))
        { sourceHarmony.Stale = true; foreach (var item in sourceHarmony.Events) item.Reviewed = false; }
        var lyrics = _karaokeDoc; var pitch = index == _vocalsTrackIndex ? null : _vocalPitchRef;
        var expanded = _rows.ToDictionary(r => r.Track.Id, r => (r.CardExpanded, r.WaveformExpanded));
        _packageLoadGeneration++; InvalidateEventEditors();
        _packageLoading = true; SessionView.IsEnabled = false;
        try
        {
            await ReplaceKaraokeSessionAsync(state);
            foreach (var row in _rows) if (expanded.TryGetValue(row.Track.Id, out var layout)) { row.CardExpanded = layout.CardExpanded; row.WaveformExpanded = layout.WaveformExpanded; }
            TracksList.Items.Refresh();
            if (lyrics is not null) ApplyKaraokeDocument(lyrics, "Trilha removida da sessão.");
            KaraokeEditorBox.Text = state.LyricsDraft ?? ""; _vocalPitchRef = pitch;
            InvalidateTimelineHarmony(); if (_songParts is not null) _songPartsStale = true;
            RecordMusicEdit(undo);
            KaraokeStatusText.Text = "Trilha excluída da sessão. O arquivo de áudio original foi mantido.";
        }
        finally { _packageLoading = false; SessionView.IsEnabled = true; MarkPackageChanged(); UpdatePackageCommands(); }
    }

    private async Task AppendWavTracksAsync(string[] paths, CancellationToken token)
    {
        if (!CanChangeAnalysis || _mixdownCancellation is not null || _karaokeTask is { IsCompleted: false })
            throw new InvalidOperationException("Aguarde o processamento desta sessão antes de importar trilhas.");
        token.ThrowIfCancellationRequested();
        var added = CreateWavSession(paths);
        if (_rows.Length + added.Tracks.Length > 256) throw new InvalidOperationException("A mesa suporta até 256 trilhas.");
        var state = CapturePackageSession() with
        {
            Tracks = _mixer.CaptureSession(0, true, 200, "default").Tracks.Concat(added.Tracks).ToArray(),
            KaraokeVocalsTrack = _vocalsTrackIndex >= 0 ? _vocalsTrackIndex : null,
            KaraokeOffsetMs = _karaokeOffsetMs, MaestroContext = BuildMaestroContext(), MaestroSummary = _maestroSummary,
            MaestroReferences = _maestroReferences, PackagePath = _packagePath, LyricsDraft = KaraokeEditorBox.Text,
        };
        // Reload the mixer using the same document data and the new sources. Keep in-memory lyrics too.
        var lyrics = _karaokeDoc; var pitch = _vocalPitchRef; var editor = KaraokeEditorPanel.Visibility;
        _packageLoading = true; SessionView.IsEnabled = false;
        try
        {
            await ReplaceKaraokeSessionAsync(state);
            if (lyrics is not null) ApplyKaraokeDocument(lyrics, "Trilhas importadas na sessão atual.");
            KaraokeEditorBox.Text = state.LyricsDraft ?? "";
            _vocalPitchRef = pitch; KaraokeEditorPanel.Visibility = editor;
            if (pitch is not null) KaraokeLearnPitchButton.Content = "Reaprender notas da voz";
            InvalidateTimelineHarmony();
            if (_songParts is not null) _songPartsStale = true;
        }
        finally { _packageLoading = false; SessionView.IsEnabled = true; MarkPackageChanged(); UpdatePackageCommands(); }
    }

    private async void StartDownloadAndSeparate()
    {
        if (_workspaceCancellation is not null || _closing || _closed) return;
        string url;
        try { url = WslAudioDownloadService.ValidateUrl(_audioLink?.Text); }
        catch (ArgumentException error) { _workspaceStatus!.Text = error.Message; return; }
        var analyze = _analyzeAfterDownload?.IsChecked == true;
        StemMixerWindow? session = null;
        await RunWorkspaceAsync(async token =>
        {
            await DownloadAndSeparateSessionAsync(url, token);
            session = ActiveSession;
        });
        if (analyze && session is not null && !_closing && !_closed)
            session.ShowFullAnalysis(startAutomatically: true);
    }

    private async Task DownloadAndSeparateSessionAsync(string url, CancellationToken token,
        Func<string, string, CancellationToken, Task<AudioUrlDownloadResult>>? download = null,
        Func<string, string, CancellationToken, Task<StemSeparationResult>>? separate = null)
    {
        var (downloaded, initial, warnings) = await PrepareDownloadSessionAsync(url, token, download, separate);
        await AddSessionTabAsync(new KaraokeWindow(initial), initial, token);
        _workspaceStatus!.Text = "Download e separação concluídos. Nova sessão aberta." +
            (warnings.Count == 0 ? "" : " " + string.Join(" ", warnings.Take(3)));
    }

    private async Task<(AudioUrlDownloadResult Audio, StemMixerSession Session, IReadOnlyList<string> Warnings)>
        PrepareDownloadSessionAsync(string url, CancellationToken token,
            Func<string, string, CancellationToken, Task<AudioUrlDownloadResult>>? download = null,
            Func<string, string, CancellationToken, Task<StemSeparationResult>>? separate = null)
    {
        url = WslAudioDownloadService.ValidateUrl(url);
        token.ThrowIfCancellationRequested();
        download ??= WslAudioDownloadService.DownloadAsWavAsync;
        var model = SelectedSeparationModel;
        separate ??= (input, output, cancellation) => WslStemSeparationService.SeparateAsync(input, output, model, cancellation);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Karaoke", "Downloads", Guid.NewGuid().ToString("N"));
        _workspaceStatus!.Text = "Baixando áudio…";
        var downloaded = await download(url, folder, token);
        token.ThrowIfCancellationRequested();
        _workspaceStatus.Text = "Separando instrumentos com Demucs…";
        var separated = await separate(downloaded.WindowsPath, Path.Combine(folder, "stems"), token);
        token.ThrowIfCancellationRequested();
        if (separated.Stems.Count == 0) throw new InvalidDataException("A separação não retornou trilhas de áudio.");
        using var mixer = new StemMixer(separated.Stems.Select(stem => new StemMixTrack(stem.Name, stem.WindowsPath, !StereoGuitarSeparation.IsCandidate(stem.Name))));
        var initial = mixer.CaptureSession(0, true, 200, "default") with { MaestroContext = new MaestroSongContext(downloaded.Title, "") };
        return (downloaded, initial, separated.Warnings);
    }

    private void ChooseWavToSeparate()
    {
        var dialog = new OpenFileDialog { Filter = "Áudio WAV (*.wav)|*.wav" };
        if (dialog.ShowDialog(this) != true) return;
        var model = SelectedSeparationModel;
        _ = RunWorkspaceAsync(token => SeparateWavSessionAsync(dialog.FileName, model, token));
    }

    private async Task SeparateWavSessionAsync(string path, string model, CancellationToken token,
        Func<string, string, string, CancellationToken, Task<StemSeparationResult>>? separate = null)
    {
        token.ThrowIfCancellationRequested();
        separate ??= WslStemSeparationService.SeparateAsync;
        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Panda", "Karaoke", "Separacoes", Guid.NewGuid().ToString("N"));
        _workspaceStatus!.Text = $"Separando WAV com {model}…";
        var result = await separate(path, output, model, token);
        token.ThrowIfCancellationRequested();
        if (result.Stems.Count == 0) throw new InvalidDataException("A separação não retornou trilhas.");
        // Preserve instrument names so the vocal detector and karaoke use the correct stem.
        using var mixer = new StemMixer(result.Stems.Select(s => new StemMixTrack(s.Name, s.WindowsPath, true)));
        var state = mixer.CaptureSession(0, true, 200, "default") with { MaestroContext = new MaestroSongContext(Path.GetFileNameWithoutExtension(path)) };
        await AddSessionTabAsync(new KaraokeWindow(state), state, token);
        _workspaceStatus.Text = $"Separação com {model} concluída. Nova sessão aberta.";
    }

    private Task RunWorkspaceAsync(Func<CancellationToken, Task> action)
    {
        if (_workspaceCancellation is not null || _closing || _closed) return Task.CompletedTask;
        return _workspaceTask = RunCoreAsync();
        async Task RunCoreAsync()
        {
            using var cancellation = new CancellationTokenSource(); _workspaceCancellation = cancellation;
            _workspaceActions!.IsEnabled = false; _workspaceCancel!.Visibility = Visibility.Visible;
            _workspaceStatus!.Text = "Preparando sessão…";
            _workspaceStatus.ToolTip = null;
            try
            {
                await action(cancellation.Token);
                if (_workspaceStatus.Text == "Preparando sessão…") _workspaceStatus.Text = "Sessão atualizada.";
            }
            catch (OperationCanceledException) { _workspaceStatus.Text = "Operação cancelada."; }
            catch (Exception error) { _workspaceStatus.Text = $"Não foi possível carregar o áudio: {error.Message}"; }
            finally { _workspaceCancellation = null; _workspaceActions.IsEnabled = true; _workspaceCancel.Visibility = Visibility.Collapsed; }
        }
    }
}
