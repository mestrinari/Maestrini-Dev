using System.Windows;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private sealed record MusicEditSnapshot(StemMixerSession Session, KaraokeLyricsDocument? Lyrics, VocalPitchReference? Pitch);
    private readonly List<MusicEditSnapshot> _musicUndo = [], _musicRedo = [];
    private bool _restoringMusicHistory;
    private void InitializeMusicHistory()
    {
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, async (_, _) => await ActiveSession.UndoMusicAsync(), (_, e) => e.CanExecute = ActiveSession.CanNavigateMusicHistory && ActiveSession._musicUndo.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, async (_, _) => await ActiveSession.RedoMusicAsync(), (_, e) => e.CanExecute = ActiveSession.CanNavigateMusicHistory && ActiveSession._musicRedo.Count > 0));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Undo, Key.Z, ModifierKeys.Control)); InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));
    }
    private bool CanNavigateMusicHistory => !_restoringMusicHistory && CanChangeAnalysis && _mixdownCancellation is null && _karaokeTask is not { IsCompleted: false };
    private MusicEditSnapshot CaptureMusicEdit() => new(CapturePackageSession() with
    { KaraokeVocalsTrack = _vocalsTrackIndex >= 0 ? _vocalsTrackIndex : null, KaraokeOffsetMs = _karaokeOffsetMs,
        PackagePath = _packagePath, LyricsDraft = KaraokeEditorBox.Text, MaestroContext = BuildMaestroContext(), MaestroSummary = _maestroSummary, MaestroReferences = _maestroReferences }, _karaokeDoc, _vocalPitchRef);
    private void RecordMusicEdit(MusicEditSnapshot before)
    {
        if (_restoringMusicHistory) return; _musicUndo.Add(before); if (_musicUndo.Count > 20) _musicUndo.RemoveAt(0); _musicRedo.Clear(); UpdateMusicHistoryButtons();
    }
    private void UpdateMusicHistoryButtons() { UndoMusicButton.IsEnabled = _musicUndo.Count > 0 && !_restoringMusicHistory; RedoMusicButton.IsEnabled = _musicRedo.Count > 0 && !_restoringMusicHistory; CommandManager.InvalidateRequerySuggested(); }
    private async void UndoMusic_Click(object sender, RoutedEventArgs e) => await UndoMusicAsync();
    private async void RedoMusic_Click(object sender, RoutedEventArgs e) => await RedoMusicAsync();
    private Task UndoMusicAsync() => NavigateMusicHistoryAsync(_musicUndo, _musicRedo);
    private Task RedoMusicAsync() => NavigateMusicHistoryAsync(_musicRedo, _musicUndo);
    private async Task NavigateMusicHistoryAsync(List<MusicEditSnapshot> from, List<MusicEditSnapshot> to)
    {
        if (from.Count == 0 || !CanNavigateMusicHistory) return;
        MusicEditSnapshot current;
        try { foreach (var editor in _eventEditors.Values.ToArray()) await editor.StopWorkAsync(); current = CaptureMusicEdit(); }
        catch (FormatException error) { KaraokeStatusText.Text = error.Message; return; }
        var target = from[^1]; _restoringMusicHistory = true; UpdateMusicHistoryButtons();
        _packageLoading = true; SessionView.IsEnabled = false;
        try
        {
            _packageLoadGeneration++; InvalidateEventEditors();
            // Keep the current layout and live levels of surviving tracks; restore removed sources by their stable IDs.
            var live = current.Session.Tracks.ToDictionary(t => t.TrackId!);
            var state = target.Session with { Tracks = target.Session.Tracks.Select(t => live.GetValueOrDefault(t.TrackId!) ?? t).ToArray(),
                MasterDb = current.Session.MasterDb, Playhead = current.Session.Playhead, ViewLayout = current.Session.ViewLayout.Clone() };
            await ReplaceKaraokeSessionAsync(state);
            if (target.Lyrics is not null) ApplyKaraokeDocument(target.Lyrics, "Edição restaurada.");
            KaraokeEditorBox.Text = state.LyricsDraft ?? ""; _vocalPitchRef = target.Pitch;
            UpdateKaraokeHarmonyCard(); RefreshEventOverlays();
            from.RemoveAt(from.Count - 1); to.Add(current); KaraokeStatusText.Text = "Edição restaurada. Salve o .panda para manter a alteração.";
        }
        catch (Exception error) { KaraokeStatusText.Text = "Não foi possível restaurar a edição: " + error.Message; }
        finally { _restoringMusicHistory = false; _packageLoading = false; SessionView.IsEnabled = true; MarkPackageChanged(); UpdatePackageCommands(); UpdateMusicHistoryButtons(); }
    }
}
