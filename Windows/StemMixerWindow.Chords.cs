using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private KaraokeChordTimeline _chordTimeline = new([]);
    private int _activeChordIndex = -1;
    private double? _lastChordSeconds;
    private bool _syncingChordSelection;
    private string _chordTimeBase = "source";
    private bool _chordStale;
    private CancellationTokenSource? _chordCancellation;
    private Task? _chordTask;
    private sealed record KaraokeChordRow(string Text);

    private void UpdateKaraokeHarmonyCard()
    {
        var context = BuildMaestroContext();
        var harmony = context.Harmony ?? context.Analysis?.Harmony ?? _maestroSummary?.KnownSong?.Harmony;
        _chordTimeBase = context.HarmonyTimeBase;
        _chordStale = context.HarmonyStale;
        if (_eventReview.Tracks.TryGetValue(MasterReviewId, out var review) && review.Edited)
        {
            harmony = new(harmony?.EstimatedKey, harmony?.KeyConfidence ?? 0, harmony?.PrimaryEngine ?? "manual",
                review.Events.Where(e => e.Kind == "chord").Select(e => new SummarizedChordSegment(e.Label, null, e.Start, e.End)).ToArray());
            _chordTimeBase = review.TimeBase; _chordStale = review.Stale;
        }
        _chordTimeline = new(harmony?.Chords ?? []);
        _activeChordIndex = -1; _lastChordSeconds = null;
        _syncingChordSelection = true;
        try
        {
            KaraokeChordList.ItemsSource = _chordTimeline.Segments.Select(chord => new KaraokeChordRow(
                $"{ChordTime(chord.StartSeconds)}–{ChordTime(chord.EndSeconds)}  {ChordLabel(DisplayChord(chord.Chord))}" +
                (string.IsNullOrWhiteSpace(chord.RomanNumeral) ? "" : $" ({chord.RomanNumeral})"))).ToArray();
            KaraokeChordList.SelectedIndex = -1;
        }
        finally { _syncingChordSelection = false; }
        var hasChords = _chordTimeline.Segments.Length > 0;
        KaraokeChordList.Visibility = hasChords ? Visibility.Visible : Visibility.Collapsed;
        KaraokeHarmonyText.Visibility = hasChords ? Visibility.Collapsed : Visibility.Visible;
        KaraokeHarmonyText.Text = "Nenhum acorde analisado nesta música.";
        KaraokeCurrentChordText.Text = "Acorde atual: —";
        KaraokeHarmonyStatus.Text = !hasChords ? "Use Analisar acordes para detectar a harmonia da mixagem atual." :
            (_chordStale ? "Cortes ou deslocamentos alterados: analise novamente para sincronizar.\n" : "") +
            $"Motor: {harmony!.PrimaryEngine} · Tom estimado: {harmony.EstimatedKey ?? "não determinado"} · {_chordTimeline.Segments.Length} evento(s)";
        InvalidateCombinedLyrics();
        UpdateChordAnalysisButton();
        UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        StartKaraokeTimerIfActive();
    }

    private static string ChordTime(double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds) || seconds >= TimeSpan.MaxValue.TotalSeconds) return "--:--";
        var time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}.{time.Milliseconds / 10:00}";
    }

    private static string ChordLabel(string chord) => chord is "N" or "N.C." ? "Sem acorde" : chord;

    private void UpdateChordPlayback(double timelineSeconds, double? sourceSeconds)
        => SetActiveChord(_chordTimeBase == "timeline" ? timelineSeconds : sourceSeconds);

    private void SetActiveChord(double? seconds, bool forceScroll = false)
    {
        _lastChordSeconds = seconds;
        var index = _chordStale ? -1 : _chordTimeline.Find(seconds);
        if (index == _activeChordIndex && !forceScroll && KaraokeChordList.SelectedIndex == index) return;
        _activeChordIndex = index;
        _syncingChordSelection = true;
        try { KaraokeChordList.SelectedIndex = index; }
        finally { _syncingChordSelection = false; }
        KaraokeCurrentChordText.Text = index < 0 ? "Acorde atual: —" : "Acorde atual: " + ChordLabel(DisplayChord(_chordTimeline.Segments[index].Chord));
        if (index >= 0 && KaraokeFollowChordsBox.IsChecked == true)
            KaraokeChordList.ScrollIntoView(KaraokeChordList.Items[index]);
    }

    private void KaraokeFollowChords_Changed(object sender, RoutedEventArgs e)
    {
        if (KaraokeChordList is not null) SetActiveChord(_lastChordSeconds, forceScroll: true);
    }

    private void KaraokeChordList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingChordSelection) return;
        SeekToKaraokeChord(KaraokeChordList.SelectedIndex);
    }

    private void KaraokeChordList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(KaraokeChordList, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (item is null) return;
        e.Handled = true;
        SeekToKaraokeChord(KaraokeChordList.ItemContainerGenerator.IndexFromContainer(item));
    }

    private void SeekToKaraokeChord(int index)
    {
        if (index < 0 || index >= _chordTimeline.Segments.Length || _chordCancellation is not null || _packageLoading) return;
        if (_chordStale) { KaraokeStatusText.Text = "Analise novamente os acordes após alterar os tempos."; SetActiveChord(_lastChordSeconds); return; }
        var start = _chordTimeline.Segments[index].StartSeconds;
        if (_chordTimeBase == "source") SeekToKaraokeWord(start);
        else SeekToKaraokePosition(start);
    }

    private void UpdateChordAnalysisButton()
    {
        if (KaraokeAnalyzeChordsButton is null) return;
        KaraokeAnalyzeChordsButton.IsEnabled = !_closed && !_closing && !_packageLoading && !_packageSaving
            && _chordCancellation is null && _mixdownCancellation is null && _mixer.TotalFrames > 0;
        KaraokeCancelChordsButton.Visibility = _chordCancellation is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void KaraokeAnalyzeChords_Click(object sender, RoutedEventArgs e)
    {
        if (!KaraokeAnalyzeChordsButton.IsEnabled) return;
        if (_maestroWindow?.IsBusy == true) { KaraokeStatusText.Text = "Aguarde a consulta do Maestro antes de analisar os acordes."; return; }
        await (_chordTask = AnalyzeKaraokeChordsAsync());
    }

    private void KaraokeCancelChords_Click(object sender, RoutedEventArgs e) => _chordCancellation?.Cancel();

    private async Task AnalyzeKaraokeChordsAsync(Func<string, CancellationToken, Task<MusicAnalysisResult>>? detector = null)
    {
        using var cancellation = new CancellationTokenSource();
        _chordCancellation = cancellation;
        var maestroContent = _maestroWindow?.Content as UIElement;
        if (maestroContent is not null) maestroContent.IsEnabled = false;
        TracksList.IsEnabled = MasterVolume.IsEnabled = false;
        KaraokeVoiceModeBox.IsEnabled = false;
        try
        {
            CancelWaveformLoad();
            UpdateChordAnalysisButton(); UpdatePackageCommands(); UpdateTimingButtons(); UpdateMixdownButtons();
            await ChangePlaybackAsync(null);
            if (_closing || _closed) return;
            PlayButton.IsEnabled = false;
            var session = _mixer.CaptureSession(0, OutputMode.SelectedIndex == 0, SelectedBufferMs,
                DeviceLatencyMode.SelectedValue as string ?? "default");
            var progress = new Progress<string>(message =>
            {
                if (!_closed && ReferenceEquals(_chordCancellation, cancellation))
                    KaraokeStatusText.Text = KaraokeHarmonyStatus.Text = message;
            });
            var (payload, effectiveMix) = await KaraokeChordAnalyzer.AnalyzeDetailedAsync(session, cancellation.Token, detector, progress, _detectionSettings);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closed || _closing) return;
            ApplyKaraokeChordAnalysis(payload, effectiveMix);
            KaraokeStatusText.Text = $"Análise concluída: {payload.Harmony!.Chords.Count} evento(s) de acordes. Salve o .panda para preservar o resultado." +
                (payload.Warnings.Count > 0 ? " " + string.Join(" ", payload.Warnings.Take(3)) : "");
        }
        catch (OperationCanceledException) { if (!_closed) { UpdateKaraokeHarmonyCard(); KaraokeStatusText.Text = "Análise de acordes cancelada."; } }
        catch (Exception error) { if (!_closed) { UpdateKaraokeHarmonyCard(); KaraokeStatusText.Text = $"Não foi possível analisar acordes: {error.Message}"; } }
        finally
        {
            _chordCancellation = null;
            if (maestroContent is not null) maestroContent.IsEnabled = true;
            if (!_closed)
            {
                TracksList.IsEnabled = MasterVolume.IsEnabled = true;
                KaraokeVoiceModeBox.IsEnabled = _vocalsTrackIndex >= 0;
                UpdateChordAnalysisButton(); UpdatePackageCommands(); UpdateTimingButtons(); UpdateMixdownButtons();
                PlayButton.IsEnabled = !_closing && _mixer.TotalFrames > 0;
            }
        }
    }

    private void ApplyKaraokeChordAnalysis(MusicTutorSessionPayload payload, System.Text.Json.JsonElement? effectiveMix = null)
    {
        EnsureEventReview(MasterReviewId);
        ArchiveHarmonyOriginal();
        _eventReview.OriginalHarmonyRuns.Add(System.Text.Json.JsonSerializer.SerializeToElement(new { harmony = payload.Harmony, harmonyTimeBase = "timeline", effectiveMix }));
        var context = BuildMaestroContext();
        var analysis = context.Analysis is { } previous ? previous with
        { Harmony = payload.Harmony, Warnings = previous.Warnings.Concat(payload.Warnings).Distinct().ToArray() } : payload;
        _maestroContext = context with { Harmony = payload.Harmony, Analysis = analysis, HarmonyTimeBase = "timeline", HarmonyStale = false, HarmonyManuallyEdited = false };
        if (!_eventReview.Tracks[MasterReviewId].Edited) { _eventReview.Tracks.Remove(MasterReviewId); EnsureEventReview(MasterReviewId); }
        MarkPackageChanged();
        UpdateKaraokeHarmonyCard();
        RefreshEventOverlays();
    }

    private void InvalidateTimelineHarmony()
    {
        if (_eventReview.Tracks.TryGetValue(MasterReviewId, out var reviewed) && reviewed.TimeBase == "timeline")
        { reviewed.Stale = true; foreach (var item in reviewed.Events) item.Reviewed = false; }
        var context = BuildMaestroContext();
        if ((context.Harmony ?? context.Analysis?.Harmony) is not null)
        {
            _maestroContext = context with { HarmonyStale = true };
            UpdateKaraokeHarmonyCard();
        }
    }
}
