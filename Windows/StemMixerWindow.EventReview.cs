using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private MusicReviewState _eventReview = new();
    private const string MasterReviewId = "master";
    private bool _committingEventReview;
    private void SeedVoiceReview(VocalPitchReference reference, bool force = false)
    {
        if (_vocalsTrackIndex < 0) return;
        var id = _rows[_vocalsTrackIndex].Track.Id;
        if (!force && _eventReview.Tracks.TryGetValue(id, out var reviewed) && reviewed.Edited) return;
        var next = MusicEventReview.FromVoice(id, reference); next.Edited = reference.ManuallyEdited;
        SuggestVoiceLinks(next);
        _eventReview.VoiceReferences[next.AnalysisId!] = reference;
        if (_eventReview.Tracks.TryGetValue(id, out var old)) next.Events.AddRange(old.Events.Where(e => e.Kind != "note").Select(e => e.Clone()));
        _eventReview.Tracks[id] = next;
    }
    private TrackEventReview EnsureEventReview(string id)
    {
        if (_eventReview.Tracks.TryGetValue(id, out var existing)) return existing;
        TrackEventReview review;
        if (id == MasterReviewId)
        {
            var context = BuildMaestroContext(); var harmony = context.Harmony ?? context.Analysis?.Harmony;
            review = new() { TrackId = id, TimeBase = context.HarmonyTimeBase, Edited = context.HarmonyManuallyEdited, Stale = context.HarmonyStale, Events = (harmony?.Chords ?? [])
                .Select(c => new MusicReviewEvent { Kind = "chord", Label = c.Chord, Start = c.StartSeconds, End = c.EndSeconds }).ToList() };
            if (harmony is not null)
            {
                review.AnalysisId = "harmony:" + Guid.NewGuid().ToString("N");
                _eventReview.HarmonyReferences[review.AnalysisId] = JsonSerializer.SerializeToElement(new { harmony, context.HarmonyTimeBase, context.HarmonyManuallyEdited });
                foreach (var item in review.Events) item.SourceAnalysisId = review.AnalysisId;
            }
        }
        else if (_vocalsTrackIndex >= 0 && _rows[_vocalsTrackIndex].Track.Id == id && _vocalPitchRef is { } pitch)
        {
            if (_eventReview.OriginalVoiceRuns.Count == 0) _eventReview.OriginalVoiceRuns.Add(pitch);
            review = MusicEventReview.FromVoice(id, pitch);
            SuggestVoiceLinks(review);
            _eventReview.VoiceReferences[review.AnalysisId!] = pitch;
            if (_instrumentAnalyses.TryGetValue(id, out var instrument))
                review.Events.AddRange(MusicEventReview.FromInstrument(id, instrument).Events.Where(e => e.Kind != "note"));
        }
        else review = _instrumentAnalyses.TryGetValue(id, out var data) ? MusicEventReview.FromInstrument(id, data) : new() { TrackId = id };
        _eventReview.Tracks[id] = review; return review;
    }
    private void SuggestVoiceLinks(TrackEventReview review)
    {
        if (_karaokeDoc is null) return;
        var revision = MusicEventReview.LyricsRevision(_karaokeDoc);
        var words = _karaokeDoc.Lines.SelectMany((line, li) => line.Words.Select((word, wi) => (Word: word, Line: li, Index: wi))).ToArray();
        foreach (var item in review.Events.Where(e => e.Kind == "note" && e.LyricsRevision is null))
        {
            var matching = words.Select(w => (w, Overlap: Math.Min(item.End, w.Word.End) - Math.Max(item.Start, w.Word.Start))).OrderByDescending(w => w.Overlap).FirstOrDefault();
            if (matching.Overlap > 0) MusicEventReview.Bind(item, _karaokeDoc, matching.w.Line, matching.w.Index, "word", 0, 0, revision);
        }
    }

    private void ArchiveVoiceOriginal(VocalPitchReference? reference)
    {
        if (reference is not null && !_eventReview.OriginalVoiceRuns.Any(r => r.Engine == reference.Engine && r.ManuallyEdited == reference.ManuallyEdited
            && r.DurationSeconds == reference.DurationSeconds && r.Points.SequenceEqual(reference.Points))) _eventReview.OriginalVoiceRuns.Add(reference);
    }
    private void ArchiveHarmonyOriginal()
    {
        var context = BuildMaestroContext();
        if (context.Harmony is { } harmony)
        {
            var value = JsonSerializer.SerializeToElement(new { harmony, context.HarmonyTimeBase, context.HarmonyManuallyEdited });
            if (_eventReview.OriginalHarmonyRuns.Count == 0 || _eventReview.OriginalHarmonyRuns[^1].GetRawText() != value.GetRawText()) _eventReview.OriginalHarmonyRuns.Add(value);
        }
    }

    private double? ReviewToTimeline(string id, double time)
    {
        var review = EnsureEventReview(id);
        if (review.TimeBase == "timeline") return time;
        var index = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, row => row.Track.Id == id);
        if (id != MasterReviewId && index < 0) return null;
        return index < 0 ? time : _mixer.GetTiming(index).ToTimeline(time, includeEnd: true);
    }

    private void OpenEventReview(string id, double? selectedTime = null, string? selectedEventId = null)
    {
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde as análises em andamento."; return; }
        var index = Array.FindIndex(_rows, r => r.Track.Id == id);
        var review = EnsureEventReview(id);
        var originals = id == MasterReviewId ? JsonSerializer.Serialize(_eventReview.OriginalHarmonyRuns, new JsonSerializerOptions { WriteIndented = true }) :
            _vocalsTrackIndex >= 0 && _rows[_vocalsTrackIndex].Track.Id == id && _vocalPitchRef is not null ?
                JsonSerializer.Serialize(_eventReview.OriginalVoiceRuns, new JsonSerializerOptions { WriteIndented = true }) :
                _instrumentHistory.TryGetValue(id, out var history) ? JsonSerializer.Serialize(history, new JsonSerializerOptions { WriteIndented = true }) : "Sem execução original disponível.";
        var dialog = new MusicEventReviewWindow(index < 0 ? "Acordes da mixagem" : _rows[index].Track.Name, review, _karaokeDoc, originals, selectedTime,
            time => ReviewToTimeline(id, time) is double timeline ? (_vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(timeline) : timeline) : null,
            (kind, owner, token) => ReanalyzeReviewAsync(id, kind, owner, token), _eventReview.Revisions.GetValueOrDefault(id) ?? [], selectedEventId) { Owner = DialogOwner };
        if (dialog.ShowDialog() == true) CommitEventReview(dialog.Result);
    }

    private void CommitEventReview(TrackEventReview draft)
    {
        MusicEventReview.Validate(draft);
        var trackIndex = Array.FindIndex(_rows, r => r.Track.Id == draft.TrackId);
        var step = _vocalPitchRef?.StepSeconds ?? _detectionSettings.VocalStepSeconds;
        if (!double.IsFinite(step) || step <= 0) step = _detectionSettings.VocalStepSeconds;
        if (draft.TrackId != MasterReviewId)
        {
            if (trackIndex < 0) throw new FormatException("Trilha indisponível.");
            var source = _mixer.CaptureSession(0, true, 200, "default").Tracks[trackIndex].Source!;
            var duration = (double)source.Frames / source.SampleRate;
            if (draft.Events.Any(e => e.End > duration + 0.03)) throw new FormatException("Os eventos precisam estar dentro da duração do áudio.");
        }
        if (trackIndex == _vocalsTrackIndex && trackIndex >= 0)
        {
            var voiceNotes = draft.Events.Where(e => e.Kind == "note").OrderBy(e => e.Start).ToArray();
            if (voiceNotes.Zip(voiceNotes.Skip(1)).Any(pair => pair.Second.Start < pair.First.End - 0.000001))
                throw new FormatException("A melodia vocal deve ter uma nota por vez. Separe as vozes ou corrija as sobreposições antes de aplicar.");
            if (voiceNotes.Sum(e => (e.End - e.Start) / step + 1) > 1_000_000) throw new FormatException("Revisão vocal muito extensa.");
        }
        draft.Stale = false;
        if (_eventReview.Tracks.TryGetValue(draft.TrackId, out var previous))
        {
            if (!_eventReview.Revisions.TryGetValue(draft.TrackId, out var revisions)) _eventReview.Revisions[draft.TrackId] = revisions = [];
            revisions.Add(previous.Clone());
        }
        _eventReview.Tracks[draft.TrackId] = draft.Clone();
        if (draft.TrackId == MasterReviewId)
        {
            ArchiveHarmonyOriginal();
            _maestroContext = BuildMaestroContext() with { HarmonyTimeBase = draft.TimeBase };
            _committingEventReview = true;
            try { ApplyManualAnalysisEdits(draft.Events.Where(e => e.Kind == "chord").Select(e => new SummarizedChordSegment(e.Label, null, e.Start, e.End)).ToArray(), null); }
            finally { _committingEventReview = false; }
        }
        else if (_vocalsTrackIndex >= 0 && _rows[_vocalsTrackIndex].Track.Id == draft.TrackId)
        {
            ArchiveVoiceOriginal(_vocalPitchRef);
            var points = new List<VocalPitchPoint>();
            foreach (var note in draft.Events.Where(e => e.Kind == "note"))
            {
                var midi = note.Midi ?? KaraokeAnalysisEditing.ParseNote(note.Label); var hz = 440 * Math.Pow(2, (midi - 69) / 12);
                for (var time = note.Start + Math.Min(step / 2, (note.End - note.Start) / 2); time < note.End; time += step)
                {
                    if (points.Count >= 1_000_000) throw new FormatException("Revisão vocal muito extensa.");
                    points.Add(new(time, hz, midi, note.Confidence ?? 0));
                }
            }
            _vocalPitchRef = new("1.0", _vocalPitchRef?.Engine ?? "manual", _vocalPitchRef?.DurationSeconds ??
                Math.Max(0.01, draft.Events.Select(e => e.End).DefaultIfEmpty(0).Max()), step, points.OrderBy(p => p.TimeSeconds).ToArray(), true);
            _vocalScoring.Reset(); _sungTrail.Clear(); UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        RefreshEventOverlays(); MarkPackageChanged();
    }

    private async Task<TrackEventReview?> ReanalyzeReviewAsync(string id, string kind, Window owner, CancellationToken token)
    {
        var config = new KaraokeDetectionSettingsWindow(_detectionSettings) { Owner = owner };
        if (config.ShowDialog() != true) return null;
        _detectionSettings = config.Result; MarkPackageChanged(); var generation = _packageLoadGeneration;
        TrackEventReview replacement;
        if (id == MasterReviewId)
        {
            if (kind != "chords") throw new InvalidOperationException("Selecione uma trilha para analisar notas ou ritmo.");
            var payload = await KaraokeChordAnalyzer.AnalyzeAsync(CapturePackageSession(), token, settings: _detectionSettings);
            ArchiveHarmonyOriginal();
            _eventReview.OriginalHarmonyRuns.Add(JsonSerializer.SerializeToElement(new { harmony = payload.Harmony, harmonyTimeBase = "timeline" }));
            replacement = new() { TrackId = id, TimeBase = "timeline", Events = payload.Harmony!.Chords.Select(c => new MusicReviewEvent { Kind = "chord", Start = c.StartSeconds, End = c.EndSeconds, Label = c.Chord }).ToList() };
            replacement.AnalysisId = "harmony:" + Guid.NewGuid().ToString("N");
            _eventReview.HarmonyReferences[replacement.AnalysisId] = JsonSerializer.SerializeToElement(new { harmony = payload.Harmony, harmonyTimeBase = "timeline" });
            foreach (var item in replacement.Events) item.SourceAnalysisId = replacement.AnalysisId;
        }
        else
        {
            var index = Array.FindIndex(_rows, row => row.Track.Id == id);
            if (index < 0) throw new InvalidOperationException("Trilha indisponível.");
            if (index == _vocalsTrackIndex && kind == "notes")
            {
                ArchiveVoiceOriginal(_vocalPitchRef);
                var original = await VocalPitchAnalyzer.LearnFromVocalsAsync(_rows[index].Track.Path, token, _detectionSettings);
                ArchiveVoiceOriginal(original); replacement = MusicEventReview.FromVoice(id, original); SuggestVoiceLinks(replacement);
                _eventReview.VoiceReferences[replacement.AnalysisId!] = original;
            }
            else
            {
                var result = await AnalyzeInstrumentAsync(index, kind == "notes", kind == "rhythm", kind == "chords", token);
                if (generation != _packageLoadGeneration) throw new OperationCanceledException();
                RecordInstrumentAnalysis(id, result);
                if (result.GetProperty("results").GetProperty(kind).GetProperty("status").GetString() != "completed")
                    throw new InvalidOperationException("A análise falhou; consulte o histórico. Os eventos anteriores foram preservados.");
                replacement = MusicEventReview.FromInstrument(id, result);
            }
            var eventKind = kind == "notes" ? "note" : kind == "chords" ? "chord" : "beat";
            replacement.Events.AddRange(EnsureEventReview(id).Events.Where(e => e.Kind != eventKind).Select(e => e.Clone()));
        }
        if (generation != _packageLoadGeneration) throw new OperationCanceledException();
        MarkPackageChanged(); return replacement;
    }

    private void RefreshEventOverlays()
    {
        foreach (var view in _inlineWaveforms)
            if (view.Tag is TrackRow row) view.SetEvents(EnsureEventReview(row.Track.Id).Events.Select(e => { var copy = e.Clone(); if (copy.Kind == "chord") copy.Label = DisplayChord(copy.Label); return copy; }));
        if (_masterWaveView is not null)
        {
            var master = EnsureEventReview(MasterReviewId);
            _masterWaveView.SetEvents(master.Stale ? [] : master.Events.Select(e => (Item: e, Start: ReviewToTimeline(MasterReviewId, e.Start), End: ReviewToTimeline(MasterReviewId, e.End)))
                .Where(e => e.Start.HasValue && e.End > e.Start).Select(e => { var item = e.Item.Clone(); item.Start = e.Start!.Value; item.End = e.End!.Value; item.Label = DisplayChord(item.Label); return item; }));
        }
    }

    private void ExportReviewedJson_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = sender as UIElement };
        foreach (var (text, approved) in new[] { ("Exportar somente eventos aprovados", true), ("Exportar rascunho completo, com pendências", false) })
        {
            var option = new System.Windows.Controls.MenuItem { Header = text }; option.Click += (_, _) => ExportReviewedJson(approved); menu.Items.Add(option);
        }
        menu.IsOpen = true;
    }
    private void ExportReviewedJson(bool onlyReviewed)
    {
        var dialog = new SaveFileDialog { Filter = "JSON revisado (*.json)|*.json", DefaultExt = ".json", FileName = "musica.revisada.json" };
        if (dialog.ShowDialog(DialogOwner) != true) return;
        try { File.WriteAllText(dialog.FileName, BuildReviewedJson(onlyReviewed)); KaraokeStatusText.Text = "JSON exportado. Originais preservados no projeto; a partitura ainda depende de revisão rítmica e notação."; }
        catch (Exception error) { KaraokeStatusText.Text = error.Message; }
    }
    private string BuildReviewedJson(bool onlyReviewed)
    {
        foreach (var row in _rows) EnsureEventReview(row.Track.Id);
        EnsureEventReview(MasterReviewId);
        var revision = MusicEventReview.LyricsRevision(_karaokeDoc);
        var tracks = _eventReview.Tracks.Values.Select(track => new
        {
            trackId = track.TrackId, track.AnalysisId,
            events = track.Events.Where(e => (!onlyReviewed || e.Reviewed && !track.Stale) && (!onlyReviewed || e.LyricsRevision is null || e.LyricsRevision == revision))
                .Select(item => new { item, range = ReviewedTimelineRange(track, item) }).Select(value => new { value.item, start = value.range.Start, end = value.range.End })
                .Where(value => value.start.HasValue && value.end > value.start)
                .OrderBy(value => value.start).Select(value => new { id = value.item.Id, kind = value.item.Kind, start = value.start, end = value.end,
                    label = value.item.Kind == "chord" ? DisplayChord(value.item.Label) : value.item.Label, midi = value.item.Midi, sourceAnalysisId = value.item.SourceAnalysisId,
                    sourceStart = value.item.Start, sourceEnd = value.item.End, reviewed = value.item.Reviewed,
                    lyric = new { scope = value.item.LyricScope, text = value.item.LyricText, line = value.item.LineIndex, word = value.item.WordIndex,
                        characterStart = value.item.CharacterStart, characterLength = value.item.CharacterLength, revision = value.item.LyricsRevision,
                        stale = value.item.LyricsRevision is not null && value.item.LyricsRevision != revision } }).ToArray()
        }).ToArray();
        double? LyricTime(double source) => _vocalsTrackIndex < 0 ? source : _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(Math.Clamp(source, _mixer.GetTiming(_vocalsTrackIndex).Start, _mixer.GetTiming(_vocalsTrackIndex).End), includeEnd: true);
        var lyricLines = _karaokeDoc?.Lines.Select((line, index) => new { id = index, start = LyricTime(line.Start), end = LyricTime(line.End), text = line.Text,
            words = line.Words.Select((word, wi) => new { id = wi, start = LyricTime(word.Start), end = LyricTime(word.End), text = word.Text }).Where(w => w.end > w.start).ToArray() }).Where(l => l.end > l.start).ToArray();
        return JsonSerializer.Serialize(new { format = "panda-reviewed-chart", schemaVersion = "1.0.0-draft", timeBase = "timeline", timeUnit = "seconds",
            onlyReviewed, lyricsRevision = revision, synchronizationOffsetMs = _karaokeOffsetMs, tracks,
            lyrics = lyricLines, sections = _songPartsStale ? null : _songParts, sectionsStale = _songPartsStale,
            originalData = "Preservado separadamente no .panda e na recuperação das abas; este arquivo contém a projeção revisada." }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    }
    private (double? Start, double? End) ReviewedTimelineRange(TrackEventReview track, MusicReviewEvent item)
    {
        if (track.TimeBase == "timeline") return (Math.Clamp(item.Start, 0, PositionSlider.Maximum), Math.Clamp(item.End, 0, PositionSlider.Maximum));
        var index = track.TrackId == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == track.TrackId);
        if (index < 0) return track.TrackId == MasterReviewId ? (item.Start, item.End) : (null, null);
        var timing = _mixer.GetTiming(index);
        return (timing.ToTimeline(Math.Max(item.Start, timing.Start)), timing.ToTimeline(Math.Min(item.End, timing.End), includeEnd: true));
    }
}
