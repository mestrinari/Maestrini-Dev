using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private KaraokeViewLayout _viewLayout = new();
    private bool _restoringLayout;
    private static readonly string[] LayoutSections = ["TransportSection", "MasterWaveSection", "VoiceWaveSection", "LyricsSection", "MaestroSection", "ChordsSection"];
    private void InitializeLayoutTracking()
    {
        RoutedEventHandler changed = (_, e) =>
        {
            if (_restoringLayout || _packageLoading || e.OriginalSource is not Expander section) return;
            string key; bool initial;
            if (section.DataContext is TrackRow row)
            {
                var path = BindingOperations.GetBindingExpression(section, Expander.IsExpandedProperty)?.ParentBinding.Path?.Path;
                var prefix = path switch { "CardExpanded" => "track:", "WaveformExpanded" => "wave:", "TimingExpanded" => "timing:", _ => null };
                if (prefix is null) return; key = prefix + row.Track.Id; initial = prefix == "track:";
            }
            else { key = section.Name; if (string.IsNullOrEmpty(key)) return; initial = key != "MasterWaveSection"; }
            if (_viewLayout.Expanded.GetValueOrDefault(key, initial) == section.IsExpanded) return;
            _viewLayout.Expanded[key] = section.IsExpanded; MarkPackageChanged();
        };
        SessionView.AddHandler(Expander.ExpandedEvent, changed); SessionView.AddHandler(Expander.CollapsedEvent, changed);
        LyricsViewTabs.SelectionChanged += (_, _) => { if (!_restoringLayout && !_packageLoading && _viewLayout.Tabs.GetValueOrDefault("lyrics") != LyricsViewTabs.SelectedIndex) { _viewLayout.Tabs["lyrics"] = LyricsViewTabs.SelectedIndex; MarkPackageChanged(); } };
        SessionView.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { if (!_restoringLayout) MarkPackageChanged(); }));
    }
    private KaraokeViewLayout CaptureViewLayout()
    {
        foreach (var row in _rows) { _viewLayout.Expanded["track:" + row.Track.Id] = row.CardExpanded; _viewLayout.Expanded["wave:" + row.Track.Id] = row.WaveformExpanded; _viewLayout.Expanded["timing:" + row.Track.Id] = row.TimingExpanded; }
        foreach (var name in LayoutSections) if (FindName(name) is Expander section) SaveLayoutSection(_viewLayout, name, section);
        foreach (var wave in _inlineWaveforms) if (wave.Tag is TrackRow row && _rows.Any(r => ReferenceEquals(r, row))) _viewLayout.Waves[row.Track.Id] = wave.CaptureView();
        if (_masterWaveView is not null) _viewLayout.Waves["master"] = _masterWaveView.CaptureView();
        foreach (var (name, value) in new[] { ("karaoke", KaraokeRow.Height), ("maestro", KaraokeMaestroCardRow.Height), ("chords", KaraokeChordsCardRow.Height), ("lyrics", KaraokeLyricsColumn.Width), ("details", KaraokeDetailsColumn.Width), ("library", KaraokeLibraryColumn.Width) })
            _viewLayout.Grids[name] = new GridLengthConverter().ConvertToInvariantString(value)!;
        _viewLayout.Expanded["karaokeVisible"] = KaraokePanel.Visibility == Visibility.Visible;
        _viewLayout.Tabs["lyrics"] = LyricsViewTabs.SelectedIndex;
        foreach (var (id, editor) in _eventEditors) editor.CaptureLayout(_viewLayout, "editor:" + id);
        return _viewLayout.Clone();
    }
    internal static void SaveLayoutSection(KaraokeViewLayout layout, string key, Expander section)
    { layout.Expanded[key] = section.IsExpanded; if (ResizableSections.Height(section) is double height) layout.Sizes[key] = height; }
    internal static void RestoreLayoutSection(KaraokeViewLayout layout, string key, Expander section)
    { if (layout.Expanded.TryGetValue(key, out var expanded)) section.IsExpanded = expanded; if (layout.Sizes.TryGetValue(key, out var height)) ResizableSections.RestoreHeight(section, height); }
    private void RestoreMainLayout()
    {
        _restoringLayout = true;
        try
        {
            foreach (var row in _rows) { row.CardExpanded = _viewLayout.Expanded.GetValueOrDefault("track:" + row.Track.Id, true); row.WaveformExpanded = _viewLayout.Expanded.GetValueOrDefault("wave:" + row.Track.Id); row.TimingExpanded = _viewLayout.Expanded.GetValueOrDefault("timing:" + row.Track.Id); }
            foreach (var name in LayoutSections) if (FindName(name) is Expander section) RestoreLayoutSection(_viewLayout, name, section);
            GridLength Read(string key, GridLength fallback)
            { try { return _viewLayout.Grids.TryGetValue(key, out var text) ? (GridLength)new GridLengthConverter().ConvertFromInvariantString(text)! : fallback; } catch { return fallback; } }
            KaraokeRow.Height = Read("karaoke", KaraokeRow.Height); KaraokeMaestroCardRow.Height = Read("maestro", KaraokeMaestroCardRow.Height); KaraokeChordsCardRow.Height = Read("chords", KaraokeChordsCardRow.Height);
            KaraokeLyricsColumn.Width = Read("lyrics", KaraokeLyricsColumn.Width); KaraokeDetailsColumn.Width = Read("details", KaraokeDetailsColumn.Width); KaraokeLibraryColumn.Width = Read("library", KaraokeLibraryColumn.Width);
            if (_viewLayout.Expanded.TryGetValue("karaokeVisible", out var visible))
            {
                KaraokePanel.Visibility = KaraokeSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                KaraokeRow.MinHeight = visible ? 260 : 0; if (!visible) KaraokeRow.Height = new GridLength(0);
                KaraokeToggleButton.Content = visible ? "Ocultar karaokê" : "Karaokê";
            }
            LyricsViewTabs.SelectedIndex = Math.Clamp(_viewLayout.Tabs.GetValueOrDefault("lyrics"), 0, 1);
        }
        finally { _restoringLayout = false; }
    }
}
