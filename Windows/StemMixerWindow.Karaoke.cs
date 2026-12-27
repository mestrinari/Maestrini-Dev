using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private static readonly Brush WordSungBrush = CreateFrozenBrush(94, 234, 212);       // #5EEAD4
    private static readonly Brush WordActiveBrush = CreateFrozenBrush(255, 209, 102);    // #FFD166
    private static readonly Brush WordUpcomingBrush = CreateFrozenBrush(241, 245, 249);  // #F1F5F9
    private static readonly Brush WordDimBrush = CreateFrozenBrush(148, 163, 184);       // #94A3B8
    private static readonly Brush WordActiveBgBrush = CreateFrozenBrush(30, 58, 95);     // #1E3A5F
    private static readonly Brush LineActiveBgBrush = CreateFrozenBrush(22, 43, 71);     // #162B47
    private static readonly Brush WordProgressBrush = CreateFrozenBrush(255, 209, 102);  // #FFD166

    private static readonly Brush PitchPerfectBrush = CreateFrozenBrush(74, 222, 128);   // #4ADE80
    private static readonly Brush PitchInTuneBrush = CreateFrozenBrush(94, 234, 212);    // #5EEAD4
    private static readonly Brush PitchWarnBrush = CreateFrozenBrush(251, 191, 36);      // #FBBF24
    private static readonly Brush PitchOffBrush = CreateFrozenBrush(248, 113, 113);      // #F87171
    private static readonly Brush PitchNeutralBrush = CreateFrozenBrush(148, 163, 184);  // #94A3B8
    private static readonly Brush PitchTargetBrush = CreateFrozenBrush(56, 189, 248);    // #38BDF8
    private static readonly Brush PitchGridBrush = CreateFrozenBrush(30, 41, 59);        // #1E293B
    private static readonly Brush PitchPlayheadBrush = CreateFrozenBrush(255, 255, 255); // #FFFFFF

    private readonly DispatcherTimer _karaokeTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly List<LineVisual> _karaokeLineVisuals = [];
    private readonly LiveVocalMonitor _vocalMonitor = new();
    private readonly VocalScoringSession _vocalScoring = new();
    private readonly Queue<(double SourceSeconds, double Midi, VocalTuningStatus Status)> _sungTrail = new();
    private long _lastTrailSampleSequence;
    private readonly KaraokeOperationTracker _operationTracker = new();
    internal KaraokeOperationTracker OperationTracker => _operationTracker;

    private int _vocalsTrackIndex = -1;
    private bool _syncingVoiceMode;
    private bool _syncingTolerance;
    private bool _syncingVocalMelodyFit;
    private bool _syncingVocalTrack;
    private KaraokeLyricsDocument? _karaokeDoc;
    private VocalPitchReference? _vocalPitchRef;
    private CancellationTokenSource? _karaokeCancellation;
    private CancellationTokenSource? _pitchCancellation;
    private Task? _karaokeTask;
    private Task? _pitchTask;
    private int _activeLineIndex = -1;
    private int _lastActiveWordIndex = -1;
    private double _karaokeOffsetMs;
    private double _toleranceCents = VocalStrictnessPreset.Default.ToleranceCents;
    private double _timeToleranceSeconds = VocalStrictnessPreset.Default.TimeToleranceSeconds;

    private sealed record WordVisual(
        KaraokeWord Word,
        Border Container,
        TextBlock Text,
        Rectangle ProgressBar);

    private sealed record LineVisual(
        Border Container,
        WrapPanel Panel,
        List<WordVisual> Words);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void InitializeKaraoke(int? vocalsTrack = null, bool packaged = false, bool hasSavedKaraoke = false)
    {
        _karaokeTimer.Tick -= KaraokeTimer_Tick;
        _karaokeTimer.Tick += KaraokeTimer_Tick;
        _vocalsTrackIndex = vocalsTrack ?? FindVocalsTrackIndex();

        PopulateMicrophones();
        PopulateVocalTrackChoices();

        if (_vocalsTrackIndex < 0)
        {
            KaraokeRecognizeButton.IsEnabled = false;
            KaraokeLearnPitchButton.IsEnabled = false;
            KaraokeVoiceModeBox.IsEnabled = false;
            SyncVocalMelodyFitBox();
            KaraokeStatusText.Text = "Nenhuma faixa de voz (vocals) encontrada nesta mesa.";
            return;
        }
        SyncVocalMelodyFitBox();

        var vocalsRow = _rows[_vocalsTrackIndex];
        _syncingVoiceMode = true;
        try
        {
            KaraokeVoiceModeBox.SelectedValue = vocalsRow.Track.Muted
                ? "mute"
                : vocalsRow.Track.VolumeDb <= -8f ? "guide" : "normal";
        }
        finally { _syncingVoiceMode = false; }

        if (hasSavedKaraoke) return;

        var lyricsSidecar = KaraokeSynchronizer.ResolveSidecar(vocalsRow.Track.Path,
            KaraokeSynchronizer.DefaultSidecarPath(vocalsRow.Track.Path), KaraokeSynchronizer.SidecarFileName, packaged);
        if (File.Exists(lyricsSidecar))
            _karaokeTask = LoadExistingKaraokeAsync(vocalsRow.Track.Path, packaged);
        else
            KaraokeStatusText.Text = $"Canal de voz detectado ({vocalsRow.Track.Name}). Você pode reconhecer a letra e/ou aprender as notas da voz.";

        var pitchSidecar = KaraokeSynchronizer.ResolveSidecar(vocalsRow.Track.Path,
            VocalPitchAnalyzer.DefaultSidecarPath(vocalsRow.Track.Path), VocalPitchAnalyzer.SidecarFileName, packaged);
        if (File.Exists(pitchSidecar))
            _pitchTask = LoadExistingVocalPitchAsync(vocalsRow.Track.Path, packaged);
    }

    private void PopulateVocalTrackChoices()
    {
        if (KaraokeVocalTrackBox is null) return;
        _syncingVocalTrack = true;
        try
        {
            var items = new List<ComboBoxItem>(_rows.Length + 1)
            {
                new() { Content = "Nenhuma (instrumental)", Tag = -1 }
            };
            foreach (var row in _rows)
                items.Add(new ComboBoxItem { Content = $"{row.Index + 1}. {row.Track.Name}", Tag = row.Index });
            KaraokeVocalTrackBox.ItemsSource = items;
            KaraokeVocalTrackBox.SelectedValue = _vocalsTrackIndex;
            KaraokeVocalTrackBox.IsEnabled = _rows.Length > 0;
        }
        finally { _syncingVocalTrack = false; }
    }

    private void KaraokeVocalTrack_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingVocalTrack) return;
        var selected = KaraokeVocalTrackBox.SelectedValue is int idx ? idx : -1;
        if (selected == _vocalsTrackIndex) return;
        if (!CanChangeAnalysis || _karaokeTask is { IsCompleted: false })
        {
            _syncingVocalTrack = true;
            try { KaraokeVocalTrackBox.SelectedValue = _vocalsTrackIndex; }
            finally { _syncingVocalTrack = false; }
            KaraokeStatusText.Text = "Aguarde as análises em andamento antes de trocar a faixa de voz.";
            return;
        }
        SetVocalsTrackIndex(selected, loadSidecars: !_packageLoading);
    }

    internal void SetVocalsTrackIndex(int newIndex, bool loadSidecars = true)
    {
        var normalized = newIndex >= 0 && newIndex < _rows.Length ? newIndex : -1;
        if (normalized != _vocalsTrackIndex) _playbackLyrics = null;
        _vocalsTrackIndex = normalized;
        if (KaraokeVocalTrackBox is not null)
        {
            _syncingVocalTrack = true;
            try { KaraokeVocalTrackBox.SelectedValue = _vocalsTrackIndex; }
            finally { _syncingVocalTrack = false; }
        }

        var hasVocals = _vocalsTrackIndex >= 0;
        KaraokeRecognizeButton.IsEnabled = hasVocals;
        KaraokeRealignButton.IsEnabled = hasVocals;
        KaraokeSyllablesButton.IsEnabled = hasVocals;
        KaraokeLearnPitchButton.IsEnabled = hasVocals;
        KaraokeVoiceModeBox.IsEnabled = hasVocals;
        SyncVocalMelodyFitBox();

        if (hasVocals)
        {
            var vocalsRow = _rows[_vocalsTrackIndex];
            _syncingVoiceMode = true;
            try
            {
                KaraokeVoiceModeBox.SelectedValue = vocalsRow.Track.Muted
                    ? "mute"
                    : vocalsRow.Track.VolumeDb <= -8f ? "guide" : "normal";
            }
            finally { _syncingVoiceMode = false; }

            if (loadSidecars)
            {
                var packaged = _packagePath is not null;
                if (_karaokeDoc is null)
                {
                    var lyricsSidecar = KaraokeSynchronizer.ResolveSidecar(vocalsRow.Track.Path,
                        KaraokeSynchronizer.DefaultSidecarPath(vocalsRow.Track.Path), KaraokeSynchronizer.SidecarFileName, packaged);
                    if (File.Exists(lyricsSidecar))
                        _karaokeTask = LoadExistingKaraokeAsync(vocalsRow.Track.Path, packaged);
                }
                if (_vocalPitchRef is null)
                {
                    var pitchSidecar = KaraokeSynchronizer.ResolveSidecar(vocalsRow.Track.Path,
                        VocalPitchAnalyzer.DefaultSidecarPath(vocalsRow.Track.Path), VocalPitchAnalyzer.SidecarFileName, packaged);
                    if (File.Exists(pitchSidecar))
                        _pitchTask = LoadExistingVocalPitchAsync(vocalsRow.Track.Path, packaged);
                }
            }
            KaraokeStatusText.Text = $"Canal de voz ativo: {vocalsRow.Track.Name}.";
        }
        else
        {
            KaraokeStatusText.Text = "Nenhuma faixa de voz selecionada (modo instrumental). Escolha uma trilha em 'Faixa de voz' para habilitar letra e afinação.";
        }

        InvalidatePitchCanvas();
        InvalidateCombinedLyrics();
        RefreshEventOverlays();
        UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        StartKaraokeTimerIfActive();
        if (!_packageLoading) MarkPackageChanged();
    }

    private void PopulateMicrophones()
    {
        try
        {
            var devices = MusicAudioCaptureService.GetInputDevices();
            KaraokeMicBox.ItemsSource = devices.Count > 0 ? devices : ["Microfone padrão"];
            KaraokeMicBox.SelectedIndex = 0;
        }
        catch
        {
            KaraokeMicBox.ItemsSource = new[] { "Microfone padrão" };
            KaraokeMicBox.SelectedIndex = 0;
        }
    }

    private int FindVocalsTrackIndex()
    {
        for (var i = 0; i < _rows.Length; i++)
        {
            var name = _rows[i].Track.Name.Trim();
            if (name.Equals("vocals", StringComparison.OrdinalIgnoreCase)
                || name.Equals("vocal", StringComparison.OrdinalIgnoreCase)
                || name.Equals("voz", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    private async Task LoadExistingKaraokeAsync(string audioPath, bool packaged)
    {
        try
        {
            var loaded = await KaraokeSynchronizer.TryLoadForSourceAsync(audioPath, packaged);
            if (_closed || loaded is null) return;
            ApplyKaraokeDocument(loaded, "Letra sincronizada carregada automaticamente.");
        }
        catch
        {
        }
    }

    private async Task LoadExistingVocalPitchAsync(string audioPath, bool packaged)
    {
        try
        {
            var loaded = await VocalPitchAnalyzer.TryLoadForSourceAsync(audioPath, packaged);
            if (_closed || loaded is null) return;
            _vocalPitchRef = loaded;
            ArchiveVoiceOriginal(loaded); SeedVoiceReview(loaded); RefreshEventOverlays();
            KaraokeLearnPitchButton.Content = "Reaprender notas da voz";
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        catch
        {
        }
    }

    internal void ShowKaraokePanel()
    {
        if (KaraokePanel.Visibility != Visibility.Visible) ToggleKaraoke_Click(this, new RoutedEventArgs());
    }

    private void ToggleKaraoke_Click(object sender, RoutedEventArgs e)
    {
        var show = KaraokePanel.Visibility != Visibility.Visible;
        KaraokePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        KaraokeSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        KaraokeRow.Height = show ? new GridLength(this is KaraokeWindow ? 4 : 2.2, GridUnitType.Star) : new GridLength(0);
        KaraokeRow.MinHeight = show ? 260 : 0;
        KaraokeToggleButton.Content = show ? "Ocultar karaokê" : "Karaokê";
        if (show)
        {
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
            StartKaraokeTimerIfActive();
        }
        else if (!_vocalMonitor.IsRunning)
        {
            _karaokeTimer.Stop();
        }
        if (!_restoringLayout && !_packageLoading) MarkPackageChanged();
    }

    private void KaraokeVoiceMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingVoiceMode || _vocalsTrackIndex < 0) return;
        var vocalsTrack = _rows[_vocalsTrackIndex].Track;
        var mode = KaraokeVoiceModeBox.SelectedValue as string ?? "normal";
        switch (mode)
        {
            case "mute":
                vocalsTrack.Muted = true;
                StatusText.Text = $"Faixa {vocalsTrack.Name} silenciada pelo atalho do karaokê.";
                break;
            case "guide":
                vocalsTrack.Muted = false;
                vocalsTrack.VolumeDb = -12f;
                StatusText.Text = $"Faixa {vocalsTrack.Name} ajustada para voz guia (-12 dB).";
                break;
            default:
                vocalsTrack.Muted = false;
                vocalsTrack.VolumeDb = 0f;
                StatusText.Text = $"Faixa {vocalsTrack.Name} em volume normal (0 dB).";
                break;
        }
    }

    internal void SyncVocalMelodyFitBox()
    {
        if (KaraokeVocalMelodyFitBox is null) return;
        _syncingVocalMelodyFit = true;
        try
        {
            KaraokeVocalMelodyFitBox.IsEnabled = _vocalsTrackIndex >= 0;
            KaraokeVocalMelodyFitBox.IsChecked = _detectionSettings.VocalMonophonicNoOverlap && _detectionSettings.FitVocalNotesToLyrics;
        }
        finally { _syncingVocalMelodyFit = false; }
    }

    private void KaraokeVocalMelodyFit_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingVocalMelodyFit) return;
        var enabled = KaraokeVocalMelodyFitBox.IsChecked == true;
        _detectionSettings = _detectionSettings with { VocalMonophonicNoOverlap = enabled, FitVocalNotesToLyrics = enabled };
        if (_packageLoading) return;
        if (_vocalsTrackIndex >= 0)
        {
            var id = _rows[_vocalsTrackIndex].Track.Id;
            if (_vocalPitchRef is not null && (!_eventReview.Tracks.TryGetValue(id, out var existing) || !existing.Edited))
            {
                SeedVoiceReview(_vocalPitchRef, analysisId: _eventReview.Tracks.GetValueOrDefault(id)?.AnalysisId);
                RefreshEventOverlays();
            }
            else if (enabled && _eventReview.Tracks.TryGetValue(id, out var trackRev) && !trackRev.Edited)
            {
                MusicEventReview.ApplyVocalMelodyOptions(trackRev, _karaokeDoc, _detectionSettings, t => LyricToReview(id, t, trackRev.TimeBase));
                SuggestVoiceLinks(trackRev);
                RefreshEventOverlays();
            }
        }
        MarkPackageChanged();
    }

    private void KaraokeStrictness_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTolerance || KaraokeStrictnessBox?.SelectedValue is not string id) return;
        var preset = VocalStrictnessPreset.All.FirstOrDefault(p => p.Id == id);
        if (preset is null) return;

        _syncingTolerance = true;
        try
        {
            _toleranceCents = preset.ToleranceCents;
            _timeToleranceSeconds = preset.TimeToleranceSeconds;
            if (KaraokeToleranceSlider is not null)
                KaraokeToleranceSlider.Value = preset.ToleranceCents;
            if (KaraokeToleranceText is not null)
                KaraokeToleranceText.Text = string.Create(CultureInfo.InvariantCulture, $"±{preset.ToleranceCents:0}¢");
            if (KaraokeAllowOctaveBox is not null)
                KaraokeAllowOctaveBox.IsChecked = preset.DefaultAllowOctave;
        }
        finally { _syncingTolerance = false; }
    }

    private void KaraokeTolerance_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _toleranceCents = e.NewValue;
        if (KaraokeToleranceText is not null)
            KaraokeToleranceText.Text = string.Create(CultureInfo.InvariantCulture, $"±{_toleranceCents:0}¢");
    }

    private void KaraokeMicToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalMonitor.IsRunning)
        {
            _vocalMonitor.Stop();
            KaraokeMicToggleButton.Content = "Ativar microfone";
            KaraokeMicLevelBar.Value = 0;
            KaraokeSungNoteText.Text = "—";
            KaraokeTuningFeedbackText.Text = "Microfone desligado";
            KaraokeTuningFeedbackText.Foreground = PitchNeutralBrush;
            if (!_playingRequested)
                _karaokeTimer.Stop();
            return;
        }

        try
        {
            var deviceIndex = Math.Max(0, KaraokeMicBox.SelectedIndex);
            _vocalMonitor.Start(deviceIndex);
            KaraokeMicToggleButton.Content = "Desligar microfone";
            KaraokeTuningFeedbackText.Text = "Ouvindo microfone…";
            KaraokeTuningFeedbackText.Foreground = PitchNeutralBrush;
            StartKaraokeTimerIfActive();
        }
        catch (Exception ex)
        {
            KaraokeStatusText.Text = $"Falha ao abrir microfone: {ex.Message}";
        }
    }

    private void KaraokeOffset_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _karaokeOffsetMs = e.NewValue;
        if (KaraokeOffsetText is not null)
            KaraokeOffsetText.Text = string.Create(CultureInfo.InvariantCulture, $"{_karaokeOffsetMs:+0;-0;0} ms");
        if (!_playingRequested)
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
    }

    private async void KaraokeLearnPitch_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalsTrackIndex < 0 || _pitchTask is { IsCompleted: false }) return;
        var vocalsRow = _rows[_vocalsTrackIndex];
        var vocalsPath = vocalsRow.Track.Path;
        var trackId = vocalsRow.Track.Id;
        var generation = _packageLoadGeneration;

        _pitchCancellation?.Cancel();
        _pitchCancellation?.Dispose();
        var cts = _pitchCancellation = new CancellationTokenSource();

        KaraokeLearnPitchButton.IsEnabled = false;
        KaraokeStatusText.Text = $"Aprendendo as notas da voz ({_detectionSettings.VocalEngine} no WSL)…";
        try
        {
            var detected = await _operationTracker.RunAsync(
                "Notas da voz",
                generation,
                () => _packageLoadGeneration,
                () => _closed,
                trackId,
                _detectionSettings.VocalEngine,
                $"conf={_detectionSettings.VocalConfidence:0.##};step={_detectionSettings.VocalStepSeconds:0.###}",
                async token =>
                {
                    var task = VocalPitchAnalyzer.LearnDetailedAsync(vocalsPath, token, _detectionSettings);
                    _pitchTask = task;
                    var res = await task;
                    return (res, KaraokeOperationState.Completed, res.Reference.SourceSha256, res.Reference.Points.Count, res.Raw.Warnings.Count, $"{res.Reference.Points.Count} pontos");
                },
                cts.Token);
            var reference = detected.Reference;
            if (!cts.IsCancellationRequested && !_closed && generation == _packageLoadGeneration)
            {
                ArchiveVoiceOriginal(_vocalPitchRef); ArchiveVoiceOriginal(reference);
                var rawId = RecordRawVoice(trackId, detected);
                var preserveReview = _vocalsTrackIndex >= 0 && _eventReview.Tracks.TryGetValue(trackId, out var voiceReview) && voiceReview.Edited;
                if (!preserveReview) { _vocalPitchRef = reference; SeedVoiceReview(reference, analysisId: rawId); }
                RefreshEventOverlays();
                MarkPackageChanged();
                _vocalScoring.Reset();
                _sungTrail.Clear();
                KaraokeLearnPitchButton.Content = "Reaprender notas da voz";
                KaraokeStatusText.Text = (preserveReview ? "Revisão manual mantida; nova referência original guardada. " : "") +
                    $"Notas da voz aprendidas ({reference.Engine}, {reference.Points.Count} pontos)." +
                    VocalCoverageWarning(trackId, _eventReview.Tracks.GetValueOrDefault(trackId));
                UpdateKaraokeDisplayForPosition(PositionSlider.Value);
                StartKaraokeTimerIfActive();
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed) KaraokeStatusText.Text = "Extração de notas da voz cancelada.";
        }
        catch (Exception ex)
        {
            if (!_closed) KaraokeStatusText.Text = $"Falha ao aprender notas da voz: {ex.Message}";
        }
        finally
        {
            if (!_closed) KaraokeLearnPitchButton.IsEnabled = _vocalsTrackIndex >= 0;
        }
    }

    private async void KaraokeRecognize_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalsTrackIndex < 0 || _karaokeTask is { IsCompleted: false }) return;
        var vocalsRow = _rows[_vocalsTrackIndex];
        var vocalsPath = vocalsRow.Track.Path;
        var trackId = vocalsRow.Track.Id;
        var generation = _packageLoadGeneration;
        var model = KaraokeModelBox.SelectedValue as string ?? "large-v3";
        var language = KaraokeLanguageBox.SelectedValue as string ?? "auto";
        var useCtc = KaraokeCtcAlignBox.IsChecked == true;

        var cts = CancelAndReplaceKaraokeCts();
        SetKaraokeBusy(true, $"Processando voz com {model} no WSL (pode levar alguns minutos na CPU)…");
        try
        {
            var doc = await _operationTracker.RunAsync(
                "Reconhecimento de letra",
                generation,
                () => _packageLoadGeneration,
                () => _closed,
                trackId,
                model,
                $"lang={language};ctc={useCtc}",
                async token =>
                {
                    var task = WslLyricsService.TranscribeAndAlignAsync(vocalsPath, model, language, useCtc, allowDownload: true, token);
                    _karaokeTask = task;
                    var res = await task;
                    var state = res.Lines.Count == 0 ? KaraokeOperationState.Partial : KaraokeOperationState.Completed;
                    return (res, state, res.SourceSha256, res.Lines.Sum(l => l.Words.Count), res.Warnings.Count, $"{res.Lines.Count} linha(s)");
                },
                cts.Token);
            if (!cts.IsCancellationRequested && !_closed && generation == _packageLoadGeneration)
            {
                if (doc.Lines.Count == 0)
                    KaraokeStatusText.Text = "Nenhuma palavra reconhecida no áudio da voz.";
                else
                    ApplyKaraokeDocument(doc, $"Letra mapeada ({doc.Language}, {doc.AlignmentEngine}, {doc.Lines.Count} linhas).",
                        preserveDraft: true);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed) KaraokeStatusText.Text = "Reconhecimento de letra cancelado.";
        }
        catch (Exception ex)
        {
            if (!_closed) KaraokeStatusText.Text = $"Falha ao reconhecer letra: {ex.Message}";
        }
        finally
        {
            SetKaraokeBusy(false);
        }
    }

    private async void KaraokeRealign_Click(object sender, RoutedEventArgs e)
    {
        if (_vocalsTrackIndex < 0 || _karaokeTask is { IsCompleted: false }) return;
        var text = KaraokeEditorBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            KaraokeStatusText.Text = "Digite ou cole a letra antes de realinhar.";
            return;
        }

        var vocalsRow = _rows[_vocalsTrackIndex];
        var vocalsPath = vocalsRow.Track.Path;
        var trackId = vocalsRow.Track.Id;
        var generation = _packageLoadGeneration;
        var language = KaraokeLanguageBox.SelectedValue as string ?? _karaokeDoc?.Language ?? "pt";
        if (language == "auto")
            language = _karaokeDoc?.Language is { Length: > 0 } prevLang && prevLang != "auto" ? prevLang : "pt";

        var cts = CancelAndReplaceKaraokeCts();
        SetKaraokeBusy(true, "Realinhando letra corrigida diretamente no áudio de voz (wav2vec2)…");
        try
        {
            var doc = await _operationTracker.RunAsync(
                "Realinhamento de letra",
                generation,
                () => _packageLoadGeneration,
                () => _closed,
                trackId,
                "wav2vec2-ctc",
                $"lang={language}",
                async token =>
                {
                    var task = WslLyricsService.AlignCustomLyricsAsync(vocalsPath, text, language, allowDownload: true, token);
                    _karaokeTask = task;
                    var res = await task;
                    var state = res.Lines.Count == 0 ? KaraokeOperationState.Partial : KaraokeOperationState.Completed;
                    return (res, state, res.SourceSha256, res.Lines.Sum(l => l.Words.Count), res.Warnings.Count, $"{res.Lines.Count} linha(s)");
                },
                cts.Token);
            if (!cts.IsCancellationRequested && !_closed && generation == _packageLoadGeneration)
            {
                if (doc.Lines.Count == 0)
                {
                    KaraokeStatusText.Text = "O alinhamento não encontrou palavras na faixa de voz.";
                    return;
                }
                var draftChanged = KaraokeEditorBox.Text != text;
                if (!draftChanged) KaraokeEditorPanel.Visibility = Visibility.Collapsed;
                ApplyKaraokeDocument(doc, $"Letra realinhada com sucesso ({doc.Lines.Count} linhas).", preserveDraft: draftChanged);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed) KaraokeStatusText.Text = "Realinhamento cancelado.";
        }
        catch (Exception ex)
        {
            if (!_closed) KaraokeStatusText.Text = $"Falha ao realinhar letra: {ex.Message}";
        }
        finally
        {
            SetKaraokeBusy(false);
        }
    }

    private void KaraokeCancel_Click(object sender, RoutedEventArgs e) => CancelKaraokeWork();

    private void KaraokeEditToggle_Click(object sender, RoutedEventArgs e)
    {
        var show = KaraokeEditorPanel.Visibility != Visibility.Visible;
        if (show && _karaokeDoc is not null && string.IsNullOrWhiteSpace(KaraokeEditorBox.Text))
            KaraokeEditorBox.Text = KaraokeSynchronizer.BuildEditableText(_karaokeDoc);
        KaraokeEditorPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private MaestroSongSummaryWindow? _maestroWindow;

    private void KaraokeMaestro_Click(object sender, RoutedEventArgs e)
    {
        if (_chordCancellation is not null) { KaraokeStatusText.Text = "Aguarde a análise de acordes antes de abrir o Maestro."; return; }
        if (_maestroWindow is not null)
        {
            if (_maestroWindow.WindowState == WindowState.Minimized) _maestroWindow.WindowState = WindowState.Normal;
            _maestroWindow.Activate();
            return;
        }
        var snapshot = _mixer.CaptureSession(0, OutputMode.SelectedIndex == 0, SelectedBufferMs,
            DeviceLatencyMode.SelectedValue as string ?? "default");
        var window = new MaestroSongSummaryWindow(_maestroSummary, BuildMaestroContext, _maestroReferences, snapshot, _maestroAudioPath) { Owner = DialogOwner };
        _maestroWindow = window;
        window.SummaryChanged += result =>
        {
            if (result is not null)
            {
                _maestroContext = result.KnownSong ?? _maestroContext;
                _maestroReferences = result.References ?? _maestroReferences;
            }
            ApplyMaestroSummary(result);
        };
        window.ContextChanged += (context, references) =>
        {
            var previous = System.Text.Json.JsonSerializer.Serialize(new { Context = _maestroContext, References = _maestroReferences });
            _maestroContext = context; _maestroReferences = references;
            UpdateKaraokeHarmonyCard();
            if (previous != System.Text.Json.JsonSerializer.Serialize(new { Context = context, References = references })) MarkPackageChanged();
        };
        window.Closed += (_, _) => _maestroWindow = null;
        window.Show();
    }

    private async void KaraokeExportLrc_Click(object sender, RoutedEventArgs e)
    {
        if (_karaokeDoc is null) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Letra Karaokê (.lrc)|*.lrc",
            DefaultExt = ".lrc",
            FileName = "letra-karaoke.lrc"
        };
        if (dialog.ShowDialog(DialogOwner) != true) return;

        try
        {
            var lrc = KaraokeSynchronizer.ExportEnhancedLrc(_karaokeDoc);
            await File.WriteAllTextAsync(dialog.FileName, lrc, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            KaraokeStatusText.Text = $"Arquivo .LRC exportado em {System.IO.Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            KaraokeStatusText.Text = $"Falha ao exportar .LRC: {ex.Message}";
        }
    }

    private async void KaraokeImportPackage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Pacotes de karaokê Panda (*.panda;*.zip)|*.panda;*.zip|Pacote Panda (*.panda)|*.panda|Pacote ZIP (*.zip)|*.zip" };
        if (dialog.ShowDialog(DialogOwner) != true) return;
        await ImportKaraokePackageAsync(dialog.FileName);
    }

    internal Task ImportKaraokePackageAsync(string path)
    {
        if (!ReferenceEquals(ActiveSession, this)) return ActiveSession.ImportKaraokePackageAsync(path);
        if (_packageImportTask is { IsCompleted: false }) return _packageImportTask;
        return _packageImportTask = ImportKaraokePackageCoreAsync(path);
    }

    private CancellationTokenSource? _packageImportCancellation;

    private async Task ImportKaraokePackageCoreAsync(string path)
    {
        if (_packageSaving) { KaraokeStatusText.Text = "Aguarde o salvamento do pacote antes de carregar outra música."; return; }
        if (!KaraokeImportPackageButton.IsEnabled || _closing || _closed) return;
        _packageLoading = true;
        UpdatePackageCommands();
        KaraokeImportPackageButton.IsEnabled = false;
        var content = SessionView;
        content.IsEnabled = false;
        using var cancellation = new CancellationTokenSource();
        _packageImportCancellation = cancellation;
        try
        {
            KaraokeStatusText.Text = "Importando áudios e letra do pacote Panda…";
            var library = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Panda", "Karaoke", "Pacotes");
            var session = await KaraokePackageImporter.ImportAsync(path, library, cancellation.Token);
            if (_closed || _closing) return;
            await ReplaceKaraokeSessionAsync(session, resetHistory: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed) KaraokeStatusText.Text = "Importação de pacote cancelada.";
        }
        catch (Exception ex)
        {
            if (!_closed) KaraokeStatusText.Text = $"Falha ao importar pacote: {ex.Message}";
        }
        finally
        {
            _packageImportCancellation = null;
            _packageLoading = false;
            content.IsEnabled = true;
            KaraokeImportPackageButton.IsEnabled = true;
            UpdatePackageCommands();
        }
    }

    private async Task ReplaceKaraokeSessionAsync(StemMixerSession session, bool resetHistory = false)
    {
        // Open and validate the replacement before releasing the current session.
        StemMixer? replacement = new StemMixer(session);
        try
        {
            _mixdownCancellation?.Cancel();
            CancelWaveformLoad();
            CancelKaraokeWork();
            await ChangePlaybackAsync(null);
            foreach (var task in new[] { _mixdownTask, _waveformTask, _karaokeTask, _pitchTask, _chordTask, _fullAnalysisTask })
            {
                if (task is null) continue;
                try { await task; }
                catch { /* Canceled work from the previous session. */ }
            }
            if (_closed || _closing) return;
            if (resetHistory)
            {
                _packageLoadGeneration++;
                InvalidateEventEditors();
                _musicUndo.Clear();
                _musicRedo.Clear();
                UpdateMusicHistoryButtons();
            }
            _maestroWindow?.Close();
            _maestroAudioPath = null;
            _maestroContext = session.MaestroContext;
            _detectionSettings = session.Detection ?? new();
            _instrumentAnalyses = session.InstrumentAnalyses;
            _maestroReferences = session.MaestroReferences;
            ApplyMaestroSummary(session.MaestroSummary);
            if (_vocalMonitor.IsRunning) KaraokeMicToggle_Click(this, new RoutedEventArgs());
            _karaokeTimer.Stop();
            var previous = _mixer;
            _packagePath = null;
            _mixer = replacement;
            replacement = null;
            previous.Dispose();
            _vocalsTrackIndex = -1;
            _sessionFileName = "karaoke.pandamix";
            _timingHistory = new StemTimingHistory(_mixer);
            _rows = Enumerable.Range(0, session.Tracks.Length)
                .Select(index => new TrackRow(index, _mixer.TrackAt(index))).ToArray();
            foreach (var row in _rows) row.UpdateTiming(_mixer.GetTiming(row.Index));
            RestoreInstrumentState(session);
            TracksList.ItemsSource = _rows;
            ObservePackageTracks();
            _waveform = null;
            _waveformTrack = null;
            _masterWaveView = null; MasterWaveformHost.Content = null;
            WaveformPanel.Visibility = Visibility.Collapsed;
            _activeLoop = null;
            _karaokeDoc = null;
            _vocalPitchRef = null;
            ResetPitchCanvasPools();
            _vocalScoring.Reset();
            _sungTrail.Clear();
            _activeLineIndex = _lastActiveWordIndex = -1;
            KaraokeLearnPitchButton.Content = "Aprender notas da voz";
            KaraokeEditorPanel.Visibility = Visibility.Collapsed;
            MasterVolume.Value = session.MasterDb;
            PositionSlider.Maximum = (double)_mixer.TotalFrames / _mixer.WaveFormat.SampleRate;
            PositionSlider.Value = Math.Min(session.Playhead, PositionSlider.Maximum);
            PositionSlider.IsEnabled = PlayButton.IsEnabled = _mixer.TotalFrames > 0;
            OutputMode.SelectedIndex = session.Wasapi ? 0 : 1;
            PlaybackBufferMode.SelectedValue = session.BufferMs.ToString(CultureInfo.InvariantCulture);
            DeviceLatencyMode.SelectedValue = session.DriverLatency;
            LoopEnabledBox.IsChecked = session.ShouldRepeat;
            LoopStartBox.Text = (session.Loop?.Start ?? 0).ToString("R", CultureInfo.CurrentCulture);
            LoopEndBox.Text = session.Loop is { } loop && !session.LoopEndsAtMixEnd
                ? loop.End.ToString("R", CultureInfo.CurrentCulture) : "";
            MixdownRangeBox.SelectedValue = session.ExportSettings.ExportLoop ? "loop" : "full";
            MixdownNormalizeBox.SelectedValue = session.ExportSettings.NormalizeDb?.ToString(CultureInfo.InvariantCulture) ?? "off";
            MixdownEncodingBox.SelectedValue = session.ExportSettings.Encoding switch
            {
                StemMixdown.Encoding.Pcm16 => "16",
                StemMixdown.Encoding.Pcm24 => "24",
                _ => "float"
            };
            InitializeKaraoke(session.KaraokeVocalsTrack, session.PackagePath is not null, session.SavedKaraoke is not null);
            KaraokeLearnPitchButton.IsEnabled = KaraokeVoiceModeBox.IsEnabled = _vocalsTrackIndex >= 0;
            KaraokeOffsetSlider.Value = session.KaraokeOffsetMs;
            SetKaraokeBusy(false);
            if (_karaokeTask is { } lyricsTask) await lyricsTask;
            if (_pitchTask is { } pitchTask) await pitchTask;
            if (_closed || _closing) return;
            if (KaraokePanel.Visibility != Visibility.Visible) ToggleKaraoke_Click(this, new RoutedEventArgs());
            _displayedSecond = -1;
            UpdateTimeText();
            UpdateTimingButtons();
            UpdateMixdownButtons();
            UpdateKaraokeDisplayForPosition(PositionSlider.Value);
            KaraokeStatusText.Text = "Pacote importado. Áudios, letra e sincronia carregados nesta janela.";
            RestoreSavedKaraoke(session);
            RestoreLyricsDraft(session.LyricsDraft ?? session.SavedKaraoke?.Draft);
            _packagePath = session.PackagePath;
            _packageDirty = false;
            UpdateKaraokeHarmonyCard();
            RestoreMainLayout();
            StatusText.Text = "Sessão de karaokê carregada do pacote Panda.";
        }
        finally { replacement?.Dispose(); }
    }

    private async void KaraokeExportPackage_Click(object sender, RoutedEventArgs e)
    {
        await ChoosePackageExportAsync();
    }

    private void ApplyKaraokeDocument(KaraokeLyricsDocument doc, string statusMessage, bool preserveDraft = false)
    {
        KaraokeSynchronizer.Validate(doc);
        var draftPending = preserveDraft && !string.IsNullOrEmpty(KaraokeEditorBox.Text) &&
            (_karaokeDoc is null || KaraokeEditorBox.Text != KaraokeSynchronizer.BuildEditableText(_karaokeDoc));
        _karaokeDoc = doc;
        if (_vocalsTrackIndex >= 0 && _eventReview.Tracks.TryGetValue(_rows[_vocalsTrackIndex].Track.Id, out var voiceReview) && !voiceReview.Edited)
        {
            if (_detectionSettings.VocalMonophonicNoOverlap || _detectionSettings.FitVocalNotesToLyrics)
            {
                if (_vocalPitchRef is not null)
                    SeedVoiceReview(_vocalPitchRef, analysisId: voiceReview.AnalysisId);
                else
                {
                    MusicEventReview.ApplyVocalMelodyOptions(voiceReview, _karaokeDoc, _detectionSettings,
                        t => LyricToReview(voiceReview.TrackId, t, voiceReview.TimeBase));
                    SuggestVoiceLinks(voiceReview);
                }
            }
            else
            {
                SuggestVoiceLinks(voiceReview);
            }
        }
        _activeLineIndex = -1;
        _lastActiveWordIndex = -1;
        KaraokeEditButton.IsEnabled = true;
        KaraokeExportLrcButton.IsEnabled = doc.Lines.Count > 0;
        KaraokeExportPackageButton.IsEnabled = doc.Lines.Count > 0;
        if (!draftPending) KaraokeEditorBox.Text = KaraokeSynchronizer.BuildEditableText(doc);
        if (doc.Warnings.Count > 0)
            statusMessage += " Aviso: " + string.Join(" ", doc.Warnings);
        if (_vocalsTrackIndex >= 0)
        {
            var id = _rows[_vocalsTrackIndex].Track.Id;
            if (_eventReview.Tracks.TryGetValue(id, out var coverageReview) && coverageReview.Events.Any(item => item.Kind == "note"))
                statusMessage += VocalCoverageWarning(id, _eventReview.Drafts.GetValueOrDefault(id) ?? coverageReview);
        }
        KaraokeStatusText.Text = statusMessage;
        RebuildAllLyricsLines(doc);
        InvalidatePitchCanvas();
        InvalidateCombinedLyrics();
        UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        StartKaraokeTimerIfActive();
        MarkPackageChanged();
        UpdatePackageCommands();
    }

    private void SetKaraokeBusy(bool busy, string? message = null)
    {
        KaraokeRecognizeButton.IsEnabled = !busy && _vocalsTrackIndex >= 0;
        KaraokeRealignButton.IsEnabled = !busy && _vocalsTrackIndex >= 0;
        KaraokeSyllablesButton.IsEnabled = !busy && _vocalsTrackIndex >= 0;
        if (KaraokeVocalTrackBox is not null) KaraokeVocalTrackBox.IsEnabled = !busy && _rows.Length > 0;
        KaraokeCancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            KaraokeStatusText.Text = message;
    }

    private CancellationTokenSource CancelAndReplaceKaraokeCts()
    {
        _karaokeCancellation?.Cancel();
        _karaokeCancellation?.Dispose();
        _karaokeCancellation = new CancellationTokenSource();
        return _karaokeCancellation;
    }

    private void CancelKaraokeWork()
    {
        _fullAnalysisCancellation?.Cancel();
        _chordCancellation?.Cancel();
        var cts = _karaokeCancellation;
        _karaokeCancellation = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        var pitchCts = _pitchCancellation;
        _pitchCancellation = null;
        if (pitchCts is not null)
        {
            pitchCts.Cancel();
            pitchCts.Dispose();
        }
    }

    private void StartKaraokeTimerIfActive()
    {
        var hasContent = _karaokeDoc is { Lines.Count: > 0 } || _vocalPitchRef is not null || _vocalMonitor.IsRunning || _chordTimeline.Segments.Length > 0;
        if (KaraokePanel.Visibility == Visibility.Visible && hasContent && (_playingRequested || _vocalMonitor.IsRunning))
            _karaokeTimer.Start();
        else
            _karaokeTimer.Stop();
    }

    private void KaraokeTimer_Tick(object? sender, EventArgs e)
    {
        if (ResizeDeferral.IsActive(DialogOwner)) return;
        if (KaraokePanel.Visibility != Visibility.Visible) return;

        UpdateKaraokeDisplayForPosition(CurrentKaraokeTimelinePosition(), fromPlaybackTimer: _playingRequested);
        UpdateWaveformCursor();
    }

    private double CurrentKaraokeTimelinePosition()
    {
        double audibleSeconds;
        if (_playingRequested && _buffer is { } buffer && !_draggingPosition && !_seekTimer.IsEnabled)
        {
            var played = buffer.PlayedFrames;
            var frame = _activeLoop?.PositionAfter(_startFrame, played) ?? _startFrame + played;
            var timelineSeconds = (double)frame / _mixer.WaveFormat.SampleRate;
            audibleSeconds = Math.Max(0.0, timelineSeconds - DriverLatencySeconds() + (_karaokeOffsetMs / 1000.0));
        }
        else
        {
            audibleSeconds = PositionSlider.Value;
        }

        return audibleSeconds;
    }

    private double DriverLatencySeconds()
    {
        var wasapi = OutputMode.SelectedIndex == 0;
        var latencyMs = (DeviceLatencyMode.SelectedValue as string, wasapi) switch
        {
            ("low", true) => 40.0,
            ("low", false) => 60.0,
            ("stable", true) => 150.0,
            ("stable", false) => 200.0,
            (_, true) => 80.0,
            _ => 100.0
        };
        return latencyMs / 1000.0;
    }

    private void UpdateKaraokeDisplayForPosition(double timelineSeconds, bool fromPlaybackTimer = false)
    {
        if (KaraokePanel.Visibility != Visibility.Visible) return;

        double? maybeSourceSeconds = _vocalsTrackIndex >= 0
            ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(timelineSeconds)
            : timelineSeconds;

        UpdateCombinedPlayback(timelineSeconds);
        UpdateLyricsScrollDisplay(maybeSourceSeconds);
        UpdateChordPlayback(timelineSeconds, maybeSourceSeconds);
        UpdateVocalPitchAndScoring(maybeSourceSeconds, fromPlaybackTimer);
    }

    private void RebuildAllLyricsLines(KaraokeLyricsDocument doc)
    {
        KaraokeLinesContainer.Children.Clear();
        _karaokeLineVisuals.Clear();

        foreach (var line in doc.Lines)
        {
            var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var wordVisuals = new List<WordVisual>(line.Words.Count);

            foreach (var word in line.Words)
            {
                var textBlock = new TextBlock
                {
                    Text = word.Text,
                    FontSize = 17,
                    FontWeight = FontWeights.Normal,
                    Foreground = WordDimBrush,
                    Margin = new Thickness(4, 2, 4, 2)
                };

                var progressBar = new Rectangle
                {
                    Height = 3,
                    Width = 0,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Fill = WordProgressBrush,
                    RadiusX = 1.5,
                    RadiusY = 1.5,
                    Visibility = Visibility.Collapsed
                };

                var stack = new StackPanel();
                stack.Children.Add(textBlock);
                stack.Children.Add(progressBar);

                var container = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(3, 1, 3, 2),
                    Margin = new Thickness(1, 0, 1, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = $"{word.Start:0.00}s – {word.End:0.00}s (clique para ir ao trecho)",
                    Child = stack
                };

                var capturedWord = word;
                container.MouseLeftButtonDown += (_, _) => SeekToKaraokeWord(capturedWord.Start);

                panel.Children.Add(container);
                wordVisuals.Add(new WordVisual(word, container, textBlock, progressBar));
            }

            var lineBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 2, 0, 2),
                Background = Brushes.Transparent,
                Child = panel
            };

            KaraokeLinesContainer.Children.Add(lineBorder);
            _karaokeLineVisuals.Add(new LineVisual(lineBorder, panel, wordVisuals));
        }
    }

    private void UpdateLyricsScrollDisplay(double? maybeSourceSeconds)
    {
        if (_karaokeDoc is not { Lines.Count: > 0 } doc || _karaokeLineVisuals.Count != doc.Lines.Count)
            return;

        var state = maybeSourceSeconds is double src
            ? KaraokeSynchronizer.FindState(doc, src)
            : KaraokePlaybackState.Empty;

        if (_activeLineIndex != state.LineIndex)
        {
            if (_activeLineIndex >= 0 && _activeLineIndex < _karaokeLineVisuals.Count)
                StyleInactiveLine(_karaokeLineVisuals[_activeLineIndex]);

            _activeLineIndex = state.LineIndex;
            _lastActiveWordIndex = -1;

            if (_activeLineIndex >= 0 && _activeLineIndex < _karaokeLineVisuals.Count)
            {
                var activeLine = _karaokeLineVisuals[_activeLineIndex];
                StyleActiveLine(activeLine);
                activeLine.Container.BringIntoView();
            }
        }

        if (_activeLineIndex >= 0 && _activeLineIndex < _karaokeLineVisuals.Count)
            UpdateLineWordHighlights(_karaokeLineVisuals[_activeLineIndex], state.WordIndex, state.WordProgress);
    }

    private static void StyleInactiveLine(LineVisual line)
    {
        line.Container.Background = Brushes.Transparent;
        foreach (var word in line.Words)
        {
            word.Text.FontSize = 17;
            word.Text.FontWeight = FontWeights.Normal;
            word.Text.Foreground = WordDimBrush;
            word.Container.Background = Brushes.Transparent;
            word.ProgressBar.Width = 0;
            word.ProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private static void StyleActiveLine(LineVisual line)
    {
        line.Container.Background = LineActiveBgBrush;
        foreach (var word in line.Words)
        {
            word.Text.FontSize = 22;
            word.Text.FontWeight = FontWeights.SemiBold;
            word.Text.Foreground = WordUpcomingBrush;
            word.ProgressBar.Visibility = Visibility.Visible;
        }
    }

    private void UpdateLineWordHighlights(LineVisual line, int activeWordIndex, double wordProgress)
    {
        for (var i = 0; i < line.Words.Count; i++)
        {
            var visual = line.Words[i];
            if (i < activeWordIndex)
            {
                if (_lastActiveWordIndex != activeWordIndex || visual.Text.Foreground != WordSungBrush)
                {
                    visual.Text.Foreground = WordSungBrush;
                    visual.Container.Background = Brushes.Transparent;
                    visual.ProgressBar.Width = visual.Text.ActualWidth > 0 ? visual.Text.ActualWidth : 0;
                }
            }
            else if (i == activeWordIndex)
            {
                visual.Text.Foreground = WordActiveBrush;
                visual.Container.Background = WordActiveBgBrush;
                var targetWidth = visual.Text.ActualWidth > 0 ? visual.Text.ActualWidth : 24.0;
                visual.ProgressBar.Width = targetWidth * Math.Clamp(wordProgress, 0.0, 1.0);
            }
            else if (_lastActiveWordIndex != activeWordIndex || visual.Text.Foreground != WordUpcomingBrush)
            {
                visual.Text.Foreground = WordUpcomingBrush;
                visual.Container.Background = Brushes.Transparent;
                visual.ProgressBar.Width = 0;
            }
        }
        _lastActiveWordIndex = activeWordIndex;
    }

    private void UpdateVocalPitchAndScoring(double? maybeSourceSeconds, bool fromPlaybackTimer)
    {
        var micRunning = _vocalMonitor.IsRunning;
        KaraokeMicLevelBar.Value = micRunning ? _vocalMonitor.LatestLevel : 0;

        var (reading, sampleSeq) = micRunning ? _vocalMonitor.GetFreshSample() : (null, 0L);
        var sungHz = reading?.Hz;
        var allowOctave = KaraokeAllowOctaveBox.IsChecked == true;

        double? pitchEvalSeconds = maybeSourceSeconds is double src
            ? (micRunning ? Math.Max(0.0, src - LiveVocalMonitor.EstimatedInputLatencySeconds) : src)
            : null;

        var target = pitchEvalSeconds is double evalTime && _vocalPitchRef is not null
            ? (micRunning
                ? VocalPitchAnalyzer.FindBestTargetInWindow(_vocalPitchRef, evalTime, _timeToleranceSeconds, sungHz, allowOctave)
                : VocalPitchAnalyzer.FindTargetAt(_vocalPitchRef, evalTime))
            : null;

        KaraokeTargetNoteText.Text = target is not null
            ? VocalPitchAnalyzer.MidiToNoteName(target.Midi)
            : "—";

        KaraokeSungNoteText.Text = sungHz is > 0
            ? VocalPitchAnalyzer.MidiToNoteName(VocalPitchAnalyzer.HzToMidi(sungHz.Value))
            : "—";

        if (!micRunning)
        {
            KaraokeTuningFeedbackText.Text = _vocalPitchRef is null
                ? "Clique em \"Aprender notas da voz\" para treinar a base"
                : "Ative o microfone para validar sua afinação";
            KaraokeTuningFeedbackText.Foreground = PitchNeutralBrush;
        }
        else
        {
            var eval = VocalPitchEvaluator.Evaluate(target, sungHz, _toleranceCents, allowOctave);

            if (fromPlaybackTimer && _vocalPitchRef is not null)
                _vocalScoring.RecordSample(eval, sampleSeq);

            if (fromPlaybackTimer && pitchEvalSeconds is double trailTime && eval.SungMidi is double sm && sampleSeq > 0 && sampleSeq != _lastTrailSampleSequence)
            {
                _lastTrailSampleSequence = sampleSeq;
                if (_sungTrail.Count > 0 && trailTime < _sungTrail.Last().SourceSeconds)
                    _sungTrail.Clear();
                _sungTrail.Enqueue((trailTime, sm, eval.Status));
                while (_sungTrail.Count > 0 && trailTime - _sungTrail.Peek().SourceSeconds > 2.5)
                    _sungTrail.Dequeue();
            }

            (KaraokeTuningFeedbackText.Text, KaraokeTuningFeedbackText.Foreground) = eval.Status switch
            {
                VocalTuningStatus.Perfect => ($"Perfeito! ({eval.CentsError:+0;-0;0}¢)", PitchPerfectBrush),
                VocalTuningStatus.InTune => ($"Afinado ({eval.CentsError:+0;-0;0}¢)", PitchInTuneBrush),
                VocalTuningStatus.SlightlySharp => ($"Um pouco alto ({eval.CentsError:+0}¢)", PitchWarnBrush),
                VocalTuningStatus.SlightlyFlat => ($"Um pouco baixo ({eval.CentsError:0}¢)", PitchWarnBrush),
                VocalTuningStatus.OffPitch => ($"Fora do tom ({eval.CentsError:+0;-0;0}¢)", PitchOffBrush),
                VocalTuningStatus.Silent => ("Cante a nota…", PitchNeutralBrush),
                _ => sungHz is > 0 ? ("Trecho instrumental", PitchNeutralBrush) : ("Aguardando voz…", PitchNeutralBrush)
            };
        }

        KaraokeScoreText.Text = _vocalScoring.ScoredFrames > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Placar: {_vocalScoring.ScorePercent:0}% · Seq: {_vocalScoring.CurrentStreak} (máx {_vocalScoring.BestStreak})")
            : "Placar: —";

        DrawPitchCanvas(maybeSourceSeconds ?? 0.0);
    }

    private sealed record PitchNoteHitTarget(string TrackId, string EventId, double Start, double End, double MinT, double TotalWindow, double Width);
    private readonly record struct PitchCanvasFrameKey(
        double Width, double Height, double MinT, double MaxT, double PlayheadQuantized,
        int VocalsTrackIndex, int Stamp, VocalPitchReference? PitchRef,
        int TrailCount, double LastTrailTime, double RhythmBpm, double RhythmOrigin, int Numerator, int Denominator);

    private int _pitchCanvasStamp;
    private PitchCanvasFrameKey? _lastPitchFrameKey;
    private bool _pitchStaticInitialized;
    private readonly TextBlock _pitchInfoLabel = new() { Foreground = Brushes.White, FontSize = 10, IsHitTestVisible = false };
    private readonly Line[] _pitchHorizontalGuides =
    [
        new() { Stroke = PitchGridBrush, StrokeThickness = 1, IsHitTestVisible = false },
        new() { Stroke = PitchGridBrush, StrokeThickness = 1, IsHitTestVisible = false },
        new() { Stroke = PitchGridBrush, StrokeThickness = 1, IsHitTestVisible = false }
    ];
    private readonly Line _pitchPlayheadLine = new() { Stroke = PitchPlayheadBrush, StrokeThickness = 1.5, Opacity = 0.75, IsHitTestVisible = false };
    private readonly List<TextBlock> _pitchRulerPool = [];
    private readonly List<Line> _pitchBeatLinePool = [];
    private readonly List<Polyline> _pitchCurvePool = [];
    private readonly List<Border> _pitchNotePool = [];
    private readonly List<Ellipse> _pitchTrailPool = [];

    internal void InvalidatePitchCanvas()
    {
        _pitchCanvasStamp++;
        _lastPitchFrameKey = null;
    }

    private void ResetPitchCanvasPools()
    {
        _pitchRulerPool.Clear();
        _pitchBeatLinePool.Clear();
        _pitchCurvePool.Clear();
        _pitchNotePool.Clear();
        _pitchTrailPool.Clear();
        _pitchStaticInitialized = false;
        _lastPitchFrameKey = null;
        _pitchCanvasStamp++;
        KaraokePitchCanvas.Children.Clear();
    }

    private void KaraokePitchCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        InvalidatePitchCanvas();
        DrawPitchCanvas(_vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(PositionSlider.Value) ?? 0 : PositionSlider.Value);
    }

    private void DrawPitchCanvas(double centerSourceSeconds)
    {
        if (!KaraokePitchCanvas.IsVisible || ResizeDeferral.IsActive(DialogOwner)) return;
        var width = KaraokePitchCanvas.ActualWidth;
        var height = KaraokePitchCanvas.ActualHeight;
        if (width <= 20 || height <= 20)
            return;

        const double pastSeconds = 2.0;
        const double futureSeconds = 4.0;
        var minT = Math.Max(0, centerSourceSeconds - pastSeconds);
        var maxT = centerSourceSeconds + futureSeconds;
        if (_selectedPitchRange is { } range && (!_playingRequested || centerSourceSeconds >= range.Start - 0.3 && centerSourceSeconds <= range.End + 0.3))
        { minT = Math.Max(0, range.Start - 0.05); maxT = Math.Max(minT + 0.2, range.End + 0.05); }
        var totalWindow = maxT - minT;
        _pitchWindowStart = minT; _pitchWindowEnd = maxT;

        var voiceId = _vocalsTrackIndex >= 0 ? _rows[_vocalsTrackIndex].Track.Id : MasterReviewId;
        var rhythm = ReviewSnapGrid(voiceId, "source");
        var beatSeconds = 60 / Math.Clamp(rhythm.Bpm, 20, 400);
        var numerator = _viewLayout.LeadSheet?.Numerator ?? 4;
        var denominator = _viewLayout.LeadSheet?.Denominator ?? 4;
        var lastTrailTime = _sungTrail.Count > 0 ? _sungTrail.Last().SourceSeconds : -1.0;

        var frameKey = new PitchCanvasFrameKey(
            Math.Round(width, 2), Math.Round(height, 2), Math.Round(minT, 4), Math.Round(maxT, 4),
            Math.Round(centerSourceSeconds, 4), _vocalsTrackIndex, _pitchCanvasStamp, _vocalPitchRef,
            _sungTrail.Count, lastTrailTime, Math.Round(rhythm.Bpm, 3), Math.Round(rhythm.Origin, 4),
            numerator, denominator);
        if (_pitchStaticInitialized && _lastPitchFrameKey == frameKey)
            return;
        _lastPitchFrameKey = frameKey;

        if (!_pitchStaticInitialized)
        {
            foreach (var guide in _pitchHorizontalGuides)
                KaraokePitchCanvas.Children.Add(guide);
            Panel.SetZIndex(_pitchInfoLabel, 2);
            KaraokePitchCanvas.Children.Add(_pitchInfoLabel);
            Panel.SetZIndex(_pitchPlayheadLine, 5);
            KaraokePitchCanvas.Children.Add(_pitchPlayheadLine);
            _pitchStaticInitialized = true;
        }

        double XAt(double t) => (t - minT) / totalWindow * width;

        _pitchInfoLabel.Text = $"{rhythm.Bpm:0.##} BPM · {numerator}/{denominator}";
        Canvas.SetLeft(_pitchInfoLabel, 4);
        Canvas.SetTop(_pitchInfoLabel, 1);

        var rulerStep = totalWindow / width * 65;
        var timeStep = new[] { 0.1, 0.25, 0.5, 1d, 2, 5, 10 }.FirstOrDefault(t => t >= rulerStep, 10);
        var rulerIdx = 0;
        for (var t = Math.Ceiling(minT / timeStep) * timeStep; t <= maxT; t += timeStep)
        {
            TextBlock label;
            if (rulerIdx < _pitchRulerPool.Count) label = _pitchRulerPool[rulerIdx];
            else
            {
                label = new TextBlock { Foreground = Brushes.White, FontSize = 9, IsHitTestVisible = false };
                Panel.SetZIndex(label, 2);
                _pitchRulerPool.Add(label);
                KaraokePitchCanvas.Children.Add(label);
            }
            label.Text = TimeSpan.FromSeconds(t).ToString(@"mm\:ss\.f");
            Canvas.SetLeft(label, Math.Min(width - 45, XAt(t)));
            Canvas.SetTop(label, height - 13);
            label.Visibility = Visibility.Visible;
            rulerIdx++;
        }
        for (var i = rulerIdx; i < _pitchRulerPool.Count; i++) _pitchRulerPool[i].Visibility = Visibility.Collapsed;

        var beatIdx = 0;
        for (var index = (long)Math.Ceiling((minT - rhythm.Origin) / beatSeconds); rhythm.Origin + index * beatSeconds <= maxT; index++)
        {
            var x = XAt(rhythm.Origin + index * beatSeconds);
            Line line;
            if (beatIdx < _pitchBeatLinePool.Count) line = _pitchBeatLinePool[beatIdx];
            else
            {
                line = new Line { Stroke = PitchGridBrush, Opacity = 0.5, IsHitTestVisible = false };
                _pitchBeatLinePool.Add(line);
                KaraokePitchCanvas.Children.Add(line);
            }
            line.X1 = line.X2 = x;
            line.Y1 = 17;
            line.Y2 = height - 15;
            line.Visibility = Visibility.Visible;
            beatIdx++;
        }
        for (var i = beatIdx; i < _pitchBeatLinePool.Count; i++) _pitchBeatLinePool[i].Visibility = Visibility.Collapsed;

        var playheadX = XAt(centerSourceSeconds);
        _pitchPlayheadLine.X1 = _pitchPlayheadLine.X2 = playheadX;
        _pitchPlayheadLine.Y1 = 0;
        _pitchPlayheadLine.Y2 = height;

        var windowPoints = new List<VocalPitchPoint>();
        if (_vocalPitchRef is { Points.Count: > 0 } pitchRef)
        {
            var low = 0;
            var high = pitchRef.Points.Count;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (pitchRef.Points[middle].TimeSeconds < minT) low = middle + 1;
                else high = middle;
            }
            for (var index = low; index < pitchRef.Points.Count && pitchRef.Points[index].TimeSeconds <= maxT; index++)
                windowPoints.Add(pitchRef.Points[index]);
        }

        double minMidi = 48.0;
        double maxMidi = 72.0;
        if (windowPoints.Count > 0)
        {
            var lo = windowPoints.Min(p => p.Midi);
            var hi = windowPoints.Max(p => p.Midi);
            var mid = (lo + hi) * 0.5;
            var halfSpan = Math.Max(10.0, (hi - lo) * 0.65);
            minMidi = mid - halfSpan;
            maxMidi = mid + halfSpan;
        }

        double YAt(double midi)
        {
            var norm = Math.Clamp((midi - minMidi) / Math.Max(1.0, maxMidi - minMidi), 0.0, 1.0);
            return height - 18 - norm * Math.Max(1, height - 38);
        }

        for (var g = 1; g <= 3; g++)
        {
            var gy = height * g / 4.0;
            var guide = _pitchHorizontalGuides[g - 1];
            guide.X1 = 0;
            guide.X2 = width;
            guide.Y1 = guide.Y2 = gy;
        }

        var curveIdx = 0;
        if (windowPoints.Count > 0)
        {
            Polyline? segment = null;
            double prevT = double.NegativeInfinity;
            foreach (var pt in windowPoints)
            {
                if (segment is null || pt.TimeSeconds - prevT > 0.16)
                {
                    if (curveIdx < _pitchCurvePool.Count)
                    {
                        segment = _pitchCurvePool[curveIdx];
                        segment.Points.Clear();
                    }
                    else
                    {
                        segment = new Polyline
                        {
                            Stroke = PitchTargetBrush,
                            StrokeThickness = 3,
                            StrokeLineJoin = PenLineJoin.Round,
                            IsHitTestVisible = false
                        };
                        Panel.SetZIndex(segment, 3);
                        _pitchCurvePool.Add(segment);
                        KaraokePitchCanvas.Children.Add(segment);
                    }
                    segment.Visibility = Visibility.Visible;
                    curveIdx++;
                }
                segment.Points.Add(new Point(XAt(pt.TimeSeconds), YAt(pt.Midi)));
                prevT = pt.TimeSeconds;
            }
        }
        for (var i = curveIdx; i < _pitchCurvePool.Count; i++)
        {
            _pitchCurvePool[i].Points.Clear();
            _pitchCurvePool[i].Visibility = Visibility.Collapsed;
        }

        var noteIdx = 0;
        if (_vocalsTrackIndex >= 0)
        {
            var id = _rows[_vocalsTrackIndex].Track.Id;
            foreach (var note in EnsureEventReview(id).Events.Where(e => e.Kind == "note" && e.End > minT && e.Start < maxT))
            {
                Border border;
                if (noteIdx < _pitchNotePool.Count) border = _pitchNotePool[noteIdx];
                else
                {
                    border = new Border
                    {
                        Height = 18,
                        Background = Brushes.DarkSlateBlue,
                        Child = new TextBlock { Foreground = Brushes.White, FontSize = 11 }
                    };
                    Panel.SetZIndex(border, 4);
                    border.MouseLeftButtonDown += (_, args) =>
                    {
                        if (border.Tag is not PitchNoteHitTarget hit) return;
                        args.Handled = true;
                        var point = hit.MinT + Math.Clamp(args.GetPosition(KaraokePitchCanvas).X / Math.Max(1, hit.Width), 0, 1) * hit.TotalWindow;
                        OpenEventReview(hit.TrackId, Math.Clamp(point, hit.Start, hit.End), hit.EventId);
                    };
                    _pitchNotePool.Add(border);
                    KaraokePitchCanvas.Children.Add(border);
                }
                border.Width = Math.Max(24, (Math.Min(maxT, note.End) - Math.Max(minT, note.Start)) / totalWindow * width);
                border.ToolTip = $"{note.Label} · {note.Start:0.000}–{note.End:0.000} s · {note.LyricText}\nClique para revisar e vincular à letra.";
                ((TextBlock)border.Child).Text = note.Label;
                border.Tag = new PitchNoteHitTarget(id, note.Id, note.Start, note.End, minT, totalWindow, width);
                Canvas.SetLeft(border, XAt(Math.Max(note.Start, minT)));
                Canvas.SetTop(border, Math.Clamp(YAt(note.Midi ?? 60) - 18, 0, Math.Max(0, height - 18)));
                border.Visibility = Visibility.Visible;
                noteIdx++;
            }
        }
        for (var i = noteIdx; i < _pitchNotePool.Count; i++)
        {
            _pitchNotePool[i].Visibility = Visibility.Collapsed;
            _pitchNotePool[i].Tag = null;
            ((TextBlock)_pitchNotePool[i].Child).Text = "";
        }

        var trailIdx = 0;
        foreach (var (t, midi, status) in _sungTrail)
        {
            if (t < minT || t > maxT) continue;
            Ellipse dot;
            if (trailIdx < _pitchTrailPool.Count) dot = _pitchTrailPool[trailIdx];
            else
            {
                dot = new Ellipse { Width = 5, Height = 5, IsHitTestVisible = false };
                Panel.SetZIndex(dot, 6);
                _pitchTrailPool.Add(dot);
                KaraokePitchCanvas.Children.Add(dot);
            }
            dot.Fill = status switch
            {
                VocalTuningStatus.Perfect => PitchPerfectBrush,
                VocalTuningStatus.InTune => PitchInTuneBrush,
                VocalTuningStatus.SlightlySharp or VocalTuningStatus.SlightlyFlat => PitchWarnBrush,
                VocalTuningStatus.OffPitch => PitchOffBrush,
                _ => PitchNeutralBrush
            };
            Canvas.SetLeft(dot, XAt(t) - 2.5);
            Canvas.SetTop(dot, YAt(midi) - 2.5);
            dot.Visibility = Visibility.Visible;
            trailIdx++;
        }
        for (var i = trailIdx; i < _pitchTrailPool.Count; i++) _pitchTrailPool[i].Visibility = Visibility.Collapsed;
    }

    private void SeekToKaraokeWord(double sourceSeconds)
    {
        SelectWordPitchRange(sourceSeconds);
        double? timelinePosition = _vocalsTrackIndex >= 0
            ? _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(sourceSeconds)
            : sourceSeconds;
        if (timelinePosition is not double target) { DrawPitchCanvas(sourceSeconds); return; }

        SeekToKaraokePosition(target);
    }

    private void SeekToKaraokePosition(double target)
    {
        // Disable a loop that would otherwise pull playback away from the requested chord.
        if (LoopEnabledBox.IsChecked == true)
        {
            try
            {
                if (ReadLoop() is { } loop && (target < loop.Start || target >= loop.End)) LoopEnabledBox.IsChecked = false;
            }
            catch (ArgumentException) { LoopEnabledBox.IsChecked = false; }
        }
        var clamped = Math.Clamp(target, 0, PositionSlider.Maximum);
        PositionSlider.Value = clamped;
        if (_playingRequested) { _seekTimer.Stop(); _seekTimer.Start(); }
        UpdateKaraokeDisplayForPosition(clamped);
        UpdateWaveformCursor();
    }
}
