using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private static KaraokeWorkspaceStore _workspaceStore = new(KaraokeWorkspaceStore.DefaultDirectory);
    internal static void ConfigurePandokeWorkspace() => _workspaceStore = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pandoke", "Karaoke", "Workspace"));
    private readonly DispatcherTimer _workspaceAutosave = new() { Interval = TimeSpan.FromSeconds(15) };
    private Task? _workspaceSnapshotTask;
    private bool _workspaceAutosaveStarted, _workspaceSavedForClose, _restoringWorkspace;
    private Task? _packageImportTask;
    private readonly List<KaraokeWorkspaceTab> _unavailableWorkspaceTabs = [];

    private void InitializeWorkspaceAutosave()
    {
        if (IsEmbeddedSession || _workspaceAutosaveStarted || _closed) return;
        _workspaceAutosaveStarted = true;
        _workspaceAutosave.Tick += async (_, _) =>
        {
            if (_closing || _restoringWorkspace || ResizeDeferral.IsActive(DialogOwner) || _workspaceSnapshotTask is { IsCompleted: false }) return;
            try { await (_workspaceSnapshotTask = SaveWorkspaceAsync()); }
            catch (Exception error) { if (_workspaceStatus is not null) _workspaceStatus.Text = $"Não foi possível salvar a recuperação das abas: {error.Message}"; }
        };
        _workspaceAutosave.Start();
    }

    private KaraokeWorkspaceTab CaptureWorkspaceTab()
    {
        if (_packageLoading) throw new InvalidOperationException("Aguarde o carregamento da sessão para salvar as abas.");
        return new(CapturePackageSession() with { KaraokeOffsetMs = _karaokeOffsetMs,
                KaraokeVocalsTrack = _vocalsTrackIndex >= 0 ? _vocalsTrackIndex : null },
            _karaokeDoc, _vocalPitchRef, KaraokeEditorBox.Text, _maestroContext is null && _rows.Length == 0 ? new("Sessão") : BuildMaestroContext(), _maestroSummary, _maestroReferences,
            _packagePath, _packageDirty, KaraokePanel.Visibility == Visibility.Visible, _toleranceCents, _timeToleranceSeconds,
            KaraokeAllowOctaveBox.IsChecked == true, KaraokeFollowChordsBox.IsChecked == true,
            KaraokeStrictnessBox.SelectedValue as string ?? "normal", KaraokeModelBox.SelectedValue as string ?? "large-v3",
            KaraokeLanguageBox.SelectedValue as string ?? "auto", KaraokeCtcAlignBox.IsChecked == true, KaraokeEditorPanel.Visibility == Visibility.Visible);
    }

    private async Task SaveWorkspaceAsync()
    {
        if (_restoringWorkspace || _sessionTabs is null || IsEmbeddedSession) return;
        var tabs = _sessionTabs.Items.OfType<TabItem>().Select(tab => (StemMixerWindow)tab.Tag).Where(s => !s._closed).ToArray();
        var snapshot = new KaraokeWorkspaceSnapshot(1, _sessionTabs.SelectedIndex,
            tabs.Select(s => s.CaptureWorkspaceTab()).Concat(_unavailableWorkspaceTabs).ToArray(), SelectedSeparationModel);
        await _workspaceStore.SaveAsync(snapshot);
    }

    private void ApplyWorkspaceTab(KaraokeWorkspaceTab saved)
    {
        _packageLoading = true;
        try
        {
            if (saved.Lyrics is not null) ApplyKaraokeDocument(saved.Lyrics, "Letra restaurada da sessão anterior.");
            _vocalPitchRef = saved.Pitch;
            if (saved.Pitch is not null) KaraokeLearnPitchButton.Content = "Reaprender notas da voz";
            _maestroContext = saved.Context; _maestroReferences = saved.References ?? [];
            ApplyMaestroSummary(saved.Summary);
            KaraokeEditorBox.Text = saved.Draft ?? "";
            KaraokeEditorPanel.Visibility = saved.EditorVisible ? Visibility.Visible : Visibility.Collapsed;
            _packagePath = saved.PackagePath;
            if (saved.KaraokeVisible) ShowKaraokePanel();
            else if (KaraokePanel.Visibility == Visibility.Visible) ToggleKaraoke_Click(this, new RoutedEventArgs());
            KaraokeStrictnessBox.SelectedValue = saved.Strictness;
            KaraokeToleranceSlider.Value = saved.ToleranceCents; _timeToleranceSeconds = saved.TimeTolerance;
            KaraokeModelBox.SelectedValue = saved.LyricsModel; KaraokeLanguageBox.SelectedValue = saved.Language;
            KaraokeCtcAlignBox.IsChecked = saved.Ctc;
            KaraokeAllowOctaveBox.IsChecked = saved.AllowOctave; KaraokeFollowChordsBox.IsChecked = saved.FollowChords;
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        finally { _packageLoading = false; _packageDirty = saved.Dirty; UpdatePackageCommands(); }
    }

    internal static async Task RestoreWorkspaceOnStartupAsync()
    {
        var saved = await _workspaceStore.LoadAsync();
        if (saved is null || saved.Tabs.Length == 0) return;
        StemMixerWindow? host = null;
        var failures = new List<string>();
        var unavailable = new List<KaraokeWorkspaceTab>();
        foreach (var tab in saved.Tabs)
        {
            try
            {
                if (tab.Session.Tracks.Length > 0) tab.Session.Validate();
                foreach (var track in tab.Session.Tracks)
                    if (!File.Exists(track.Path)) throw new FileNotFoundException("Áudio da recuperação ausente", track.Path);
                var initial = tab.Session with { MaestroContext = tab.Context, MaestroSummary = tab.Summary,
                    MaestroReferences = tab.References ?? [], PackagePath = tab.PackagePath, LyricsDraft = tab.Draft };
                if (host is null)
                {
                    host = new KaraokeWindow(initial) { _restoringWorkspace = true };
                    host.InitializeSessionWorkspace(); await host.StartSessionAsync(initial);
                    host.ApplyWorkspaceTab(tab);
                }
                else
                {
                    var session = new KaraokeWindow(initial);
                    await host.AddSessionTabAsync(session, initial, CancellationToken.None);
                    session.ApplyWorkspaceTab(tab);
                }
            }
            catch (Exception error) { failures.Add(error.Message); unavailable.Add(tab); }
        }
        if (host is null)
            throw new InvalidDataException("Nenhuma aba pôde ser restaurada. Os arquivos de recuperação foram preservados. " + string.Join(" ", failures.Take(2)));
        host._unavailableWorkspaceTabs.AddRange(unavailable);
        host._separationModel!.SelectedItem = saved.SeparationModel;
        host._sessionTabs!.SelectedIndex = Math.Clamp(saved.SelectedTab, 0, host._sessionTabs.Items.Count - 1);
        host._restoringWorkspace = false;
        host._workspaceStatus!.Text = failures.Count == 0 ? "Abas e sessões restauradas. Reprodução parada." :
            $"Sessões restauradas; {failures.Count} aba(s) indisponível(is): " + string.Join(" ", failures.Take(2));
        host.Show();
    }

    private async Task PrepareWorkspaceSnapshotAsync()
    {
        foreach (var editor in _eventEditors.Values.ToArray()) await editor.StopWorkAsync();
        CaptureEditorDrafts();
        _packageImportCancellation?.Cancel();
        if (_packageImportTask is { } import) await import;
        if (_sessionStartTask is { } start) await start;
        _mixdownCancellation?.Cancel(); CancelWaveformLoad(); CancelKaraokeWork();
        await ChangePlaybackAsync(null);
        foreach (var task in new[] { _mixdownTask, _waveformTask, _karaokeTask, _pitchTask, _chordTask, _fullAnalysisTask, _packageSaveTask })
        { if (task is not null) { try { await task; } catch { } } }
    }
}
