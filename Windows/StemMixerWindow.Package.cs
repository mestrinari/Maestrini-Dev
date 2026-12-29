using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private string? _packagePath;
    private bool _packageLoading = true;
    private bool _packageSaving;
    private bool _packageDirty;
    private long _packageRevision;
    private int _packageLoadGeneration;
    private Task? _packageSaveTask;
    private readonly List<StemMixTrack> _packageObservedTracks = [];

    private void InitializePackageTracking(StemMixerSession? session)
    {
        _packagePath = session?.PackagePath;
        ObservePackageTracks();
        SessionView.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { Name: "MasterVolume" or "KaraokeOffsetSlider" } field)
            {
                if (!_packageLoading && field.Name == "MasterVolume" && _songParts is not null) _songPartsStale = true;
                MarkPackageChanged();
            }
        }));
        SessionView.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { Name: "KaraokeEditorBox" or "LoopStartBox" or "LoopEndBox" }) MarkPackageChanged();
        }));
        RoutedEventHandler loopChanged = (_, e) => { if (ReferenceEquals(e.OriginalSource, LoopEnabledBox)) MarkPackageChanged(); };
        SessionView.AddHandler(ToggleButton.CheckedEvent, loopChanged); SessionView.AddHandler(ToggleButton.UncheckedEvent, loopChanged);
        SessionView.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { Name: "MixdownRangeBox" or "MixdownNormalizeBox" or "MixdownEncodingBox"
                or "OutputMode" or "PlaybackBufferMode" or "DeviceLatencyMode" }) MarkPackageChanged();
        }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, async (_, _) => await ActiveSession.SaveCurrentPackageAsync(),
            (_, e) => e.CanExecute = ActiveSession.SavePackageButton.IsEnabled));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        UpdatePackageCommands();
    }

    private async Task FinishPackageInitializationAsync(StemMixerSession? session)
    {
        var generation = _packageLoadGeneration;
        foreach (var task in new[] { _karaokeTask, _pitchTask })
        {
            if (task is null) continue;
            try { await task; } catch { }
        }
        if (_closed || generation != _packageLoadGeneration) return;
        RestoreSavedKaraoke(session);
        RestoreLyricsDraft(session?.LyricsDraft ?? session?.SavedKaraoke?.Draft);
        _packageLoading = false; _packageDirty = false; UpdatePackageCommands();
    }

    private void RestoreSavedKaraoke(StemMixerSession? session)
    {
        _playbackLyrics = session?.PlaybackLyrics;
        if (session?.SavedKaraoke is not { } saved) return;
        if (saved.Lyrics is { } lyrics) ApplyKaraokeDocument(lyrics, "Letra sincronizada restaurada.");
        _vocalPitchRef = saved.Pitch;
        if (saved.Pitch is { } pitch) SeedVoiceReview(pitch);
        KaraokeLearnPitchButton.Content = saved.Pitch is null ? "Aprender notas da voz" : "Reaprender notas da voz";
        UpdateKaraokeDisplayForPosition(PositionSlider.Value);
    }

    private void RestoreLyricsDraft(string? draft)
    {
        if (draft is null) return;
        KaraokeEditorBox.Text = draft;
        KaraokeEditorPanel.Visibility = Visibility.Visible;
        KaraokeStatusText.Text = "Rascunho de letra restaurado. Realinhe para atualizar a letra sincronizada.";
    }

    private void ObservePackageTracks()
    {
        foreach (var track in _packageObservedTracks) track.PropertyChanged -= PackageTrackChanged;
        _packageObservedTracks.Clear();
        foreach (var row in _rows)
        {
            _packageObservedTracks.Add(row.Track);
            row.Track.PropertyChanged += PackageTrackChanged;
        }
    }

    private void PackageTrackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_packageLoading && _songParts is not null) _songPartsStale = true;
        if (e.PropertyName is "Enabled" or "Muted" or "Solo" or "VolumeDb" or "Pan") MarkPackageChanged();
    }

    private void MarkPackageChanged()
    {
        if (_packageLoading || _closed) return;
        _packageRevision++;
        _packageDirty = true;
        UpdatePackageCommands();
    }

    private void UpdatePackageCommands()
    {
        if (SavePackageButton is null) return;
        var ready = !_packageLoading && !_packageSaving && !_closing && !_closed && _chordCancellation is null && _rows.Length > 0;
        SavePackageButton.IsEnabled = ready;
        SaveMixOnlyButton.IsEnabled = ready && _packagePath is not null;
        KaraokeExportPackageButton.IsEnabled = ready;
        SavePackageButton.Content = _packagePath is null ? "Salvar pacote (.panda)…" : "Salvar alterações";
        SavePackageButton.ToolTip = _packagePath is null ? "Salvar os áudios e dados em um novo pacote." :
            (_packageDirty ? "Há alterações para salvar em " : "Salvar novamente em ") + _packagePath;
        var name = _packagePath is null ? (this is KaraokeWindow ? "Panda · Karaokê" : "Panda · Mesa de stems") :
            "Panda · Karaokê · " + Path.GetFileName(_packagePath);
        Title = name + (_packageDirty ? " *" : "");
        UpdateSessionTabTitle();
        CommandManager.InvalidateRequerySuggested();
        UpdateChordAnalysisButton();
    }

    private async void SavePackage_Click(object sender, RoutedEventArgs e) => await SaveCurrentPackageAsync();

    private async void SaveMixOnly_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveMixOnlyButton.IsEnabled || _packagePath is not { } path) return;
        await (_packageSaveTask = SaveMixOnlyAsync(path));
    }

    private async Task SaveMixOnlyAsync(string path)
    {
        _packageSaving = true;
        UpdatePackageCommands();
        try
        {
            var mix = _mixer.CaptureSession(PositionSlider.Value, OutputMode.SelectedIndex == 0,
                SelectedBufferMs, DeviceLatencyMode.SelectedValue as string ?? "default");
            await KaraokePackageMix.SaveAsync(path, mix);
            if (!_closed) KaraokeStatusText.Text = $"Mixagem salva em {Path.GetFileName(path)}.";
        }
        catch (Exception error)
        {
            if (!_closed) KaraokeStatusText.Text = $"Não foi possível salvar a mixagem: {error.Message}";
        }
        finally
        {
            _packageSaving = false;
            if (!_closed) UpdatePackageCommands();
        }
    }

    private async Task SaveCurrentPackageAsync()
    {
        if (!SavePackageButton.IsEnabled) return;
        if (_packagePath is null) { await ChoosePackageExportAsync(); return; }
        await (_packageSaveTask = WritePackageAsync(_packagePath, true));
    }

    private async Task ChoosePackageExportAsync(Window? owner = null)
    {
        if (_packageSaving || _packageLoading || _rows.Length == 0) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Pacote de karaokê Panda (*.panda)|*.panda|Pacote ZIP (*.zip)|*.zip", DefaultExt = ".panda",
            FileName = _packagePath is null ? "karaoke.panda" : Path.GetFileNameWithoutExtension(_packagePath) + ".panda"
        };
        if (dialog.ShowDialog(owner ?? DialogOwner) != true) return;
        var path = Path.GetFullPath(dialog.FileName);
        var bind = _packagePath is null || string.Equals(_packagePath, path, StringComparison.OrdinalIgnoreCase);
        await (_packageSaveTask = WritePackageAsync(path, bind));
    }

    private StemMixerSession CapturePackageSession()
    {
        CaptureEditorDrafts();
        var export = SelectedExportSettings;
        var repeat = LoopEnabledBox.IsChecked == true;
        var automaticEnd = string.IsNullOrWhiteSpace(LoopEndBox.Text);
        var hasMarkers = repeat || export.ExportLoop || !automaticEnd || !TrySeconds(LoopStartBox.Text, out var start) || start != 0;
        var loop = hasMarkers ? ReadLoop(exportRange: true) : null;
        loop?.Resolve(_mixer);
        return _mixer.CaptureSession(PositionSlider.Value, OutputMode.SelectedIndex == 0, SelectedBufferMs,
            DeviceLatencyMode.SelectedValue as string ?? "default") with
        {
            Loop = loop, RepeatLoop = repeat, LoopEndsAtMixEnd = loop is not null && automaticEnd, Export = export,
            ViewLayout = CaptureViewLayout(), PlaybackLyrics = _playbackLyrics, Review = _eventReview.Clone(), InstrumentHistory = _instrumentHistory.ToDictionary(p => p.Key, p => p.Value.ToList()),
            SongParts = _songParts, SongPartsStale = _songPartsStale, ChordReplacements = new(_chordReplacements), InstrumentAnalyses = new(_instrumentAnalyses), Detection = _detectionSettings
        };
    }

    private async Task WritePackageAsync(string path, bool bind)
    {
        if (_packageSaving || _rows.Length == 0) return;
        _packageSaving = true; UpdatePackageCommands();
        var revision = _packageRevision;
        try
        {
            var session = CapturePackageSession();
            var draft = KaraokeEditorBox.Text;
            KaraokeStatusText.Text = "Salvando pacote Panda…";
            await KaraokePackageExporter.ExportAsync(path, session, _karaokeDoc, _vocalsTrackIndex, _vocalPitchRef,
                _karaokeOffsetMs, _maestroSummary, BuildMaestroContext(), _maestroReferences, draft);
            if (_closed) return;
            if (bind)
            {
                _packagePath = path;
                _packageDirty = revision != _packageRevision;
            }
            KaraokeStatusText.Text = $"Pacote salvo: {Path.GetFileName(path)}." +
                ((_karaokeDoc is null || draft != KaraokeSynchronizer.BuildEditableText(_karaokeDoc)) ? " Rascunho preservado; realinhe para atualizar a sincronização da letra." : "") +
                (bind && _packageDirty ? " Há alterações posteriores que ainda precisam ser salvas." : "");
        }
        catch (Exception error)
        {
            if (!_closed) KaraokeStatusText.Text = $"Não foi possível salvar o pacote: {error.Message}";
        }
        finally { _packageSaving = false; if (!_closed) UpdatePackageCommands(); }
    }
}
