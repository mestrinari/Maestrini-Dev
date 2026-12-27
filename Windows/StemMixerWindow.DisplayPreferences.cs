using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private EventTableViewState TrackDisplaySettings(string id)
    {
        var key = "editor:" + id;
        if (_viewLayout.Tables.TryGetValue(key, out var settings)) return settings.Clone();
        // Old packages stored independent flags on the waveform. Migrate once to shared preferences.
        _viewLayout.Waves.TryGetValue(id, out var wave); wave ??= _viewLayout.Waves.GetValueOrDefault(key);
        var migrated = new EventTableViewState();
        if (wave is not null) { migrated.Notes = wave.Notes; migrated.Chords = wave.Chords; migrated.Beats = wave.Beats; migrated.Words = wave.Words; }
        else if (_rows.FirstOrDefault(r => r.Track.Id == id) is { } row && InstrumentViewPreset.MatchName(row.Track.Name) is { } preset)
        { migrated.PresetId = preset.Id; migrated.PresetWasAutomatic = true; migrated.Notes = preset.Notes; migrated.Chords = preset.Chords; migrated.Beats = preset.Beats; }
        _viewLayout.Tables[key] = migrated.Clone(); return migrated;
    }
    private bool SetTrackDisplaySettings(string id, EventTableViewState settings, MusicEventReviewWindow? origin = null)
    {
        if (_eventEditors.TryGetValue(id, out var editor) && editor != origin && !editor.TryApplyDisplaySettings(settings)) return false;
        _viewLayout.Tables["editor:" + id] = settings.Clone();
        foreach (var key in new[] { id, "editor:" + id }) if (_viewLayout.Waves.TryGetValue(key, out var saved))
        { saved.Notes = settings.Notes; saved.Chords = settings.Chords; saved.Beats = settings.Beats; saved.Words = settings.Words; }
        foreach (var wave in _inlineWaveforms) if (wave.Tag is TrackRow row && row.Track.Id == id) { wave.SetEventVisibility(settings.Notes, settings.Chords, settings.Beats); wave.SetWordVisibility(settings.Words); }
        if (id == MasterReviewId && _masterWaveView is not null) { _masterWaveView.SetEventVisibility(settings.Notes, settings.Chords, settings.Beats); _masterWaveView.SetWordVisibility(settings.Words); }
        if (origin is null) MarkPackageChanged(); return true;
    }
    private void WaveEventVisibilityChanged(string id, InstrumentWaveformView wave, bool notes, bool chords, bool beats)
    {
        var previous = TrackDisplaySettings(id); var next = previous.Clone(); next.Notes = notes; next.Chords = chords; next.Beats = beats; next.PresetId = null; next.PresetWasAutomatic = false;
        if (!SetTrackDisplaySettings(id, next)) wave.SetEventVisibility(previous.Notes, previous.Chords, previous.Beats);
    }
    private void WaveWordVisibilityChanged(string id, InstrumentWaveformView wave, bool words)
    { var previous = TrackDisplaySettings(id); var next = previous.Clone(); next.Words = words; if (!SetTrackDisplaySettings(id, next)) wave.SetWordVisibility(previous.Words); }
    private void SynchronizeWaveDisplay(string id, InstrumentWaveformView wave)
    {
        var settings = TrackDisplaySettings(id); wave.SetEventVisibility(settings.Notes, settings.Chords, settings.Beats); wave.SetWordVisibility(settings.Words);
    }
}
