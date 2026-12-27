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
    private void SeedVoiceReview(VocalPitchReference reference, bool force = false, string? analysisId = null)
    {
        if (_vocalsTrackIndex < 0) return;
        var id = _rows[_vocalsTrackIndex].Track.Id;
        if (!force && _eventReview.Tracks.TryGetValue(id, out var reviewed) && reviewed.Edited) return;
        var next = MusicEventReview.FromVoice(id, reference); next.Edited = reference.ManuallyEdited;
        if (analysisId is not null) { next.AnalysisId = analysisId; foreach (var item in next.Events) item.SourceAnalysisId = analysisId; }
        MusicEventReview.ApplyVocalMelodyOptions(next, _karaokeDoc, _detectionSettings.VocalMonophonicNoOverlap,
            _detectionSettings.FitVocalNotesToLyrics, t => LyricToReview(id, t, next.TimeBase));
        SuggestVoiceLinks(next);
        LinkVoiceReference(next.AnalysisId!, reference);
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
            MusicEventReview.ApplyVocalMelodyOptions(review, _karaokeDoc, _detectionSettings.VocalMonophonicNoOverlap,
                _detectionSettings.FitVocalNotesToLyrics, t => LyricToReview(id, t, review.TimeBase));
            SuggestVoiceLinks(review);
            LinkVoiceReference(review.AnalysisId!, pitch);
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
        foreach (var item in review.Events.Where(e => e.Kind == "note" && !e.Reviewed && e.LyricsRevision is null))
        {
            if(KaraokeSyllableAlignment.Suggest(item,_karaokeDoc,item.Start,item.End))continue;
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
    private void LinkVoiceReference(string id, VocalPitchReference reference)
    {
        ArchiveVoiceOriginal(reference);
        _eventReview.VoiceReferenceIds[id] = _eventReview.OriginalVoiceRuns.FindIndex(r => r.Engine == reference.Engine && r.ManuallyEdited == reference.ManuallyEdited
            && r.DurationSeconds == reference.DurationSeconds && r.Points.SequenceEqual(reference.Points));
    }
    private string RecordRawVoice(string trackId, VocalPitchAnalysis result)
    {
        var id = "voice:" + Guid.NewGuid().ToString("N");
        _eventReview.RawVoiceRuns.Add(JsonSerializer.SerializeToElement(new { analysisId = id, trackId, createdAt = DateTimeOffset.UtcNow, parameters = result.Settings, result = result.Raw }));
        LinkVoiceReference(id, result.Reference); MarkPackageChanged(); return id;
    }

    private double? ReviewToTimeline(string id, double time)
    {
        var review = EnsureEventReview(id);
        if (review.TimeBase == "timeline") return time;
        var index = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, row => row.Track.Id == id);
        if (id != MasterReviewId && index < 0) return null;
        return index < 0 ? time : _mixer.GetTiming(index).ToTimeline(time, includeEnd: true);
    }

    private bool _selectingFromScore;
    private readonly Dictionary<string, MusicEventReviewWindow> _eventEditors = [];
    private void OpenEventReview(string id, double? selectedTime = null, string? selectedEventId = null)
    {
        if (_eventEditors.TryGetValue(id, out var current)) { if (selectedEventId is not null || selectedTime.HasValue) current.SelectEvent(selectedEventId, selectedTime); if (!current.IsVisible) current.Show(); if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal; if(!_selectingFromScore) current.Activate(); return; }
        if (!CanChangeAnalysis) { KaraokeStatusText.Text = "Aguarde as análises em andamento."; return; }
        var generation = _packageLoadGeneration;
        var index = Array.FindIndex(_rows, r => r.Track.Id == id);
        var review = WithReviewWords(id, _eventReview.Drafts.GetValueOrDefault(id) ?? EnsureEventReview(id));
        var originals = id == MasterReviewId ? JsonSerializer.Serialize(_eventReview.OriginalHarmonyRuns, new JsonSerializerOptions { WriteIndented = true }) :
            _vocalsTrackIndex >= 0 && _rows[_vocalsTrackIndex].Track.Id == id && _vocalPitchRef is not null ?
                JsonSerializer.Serialize(new { rawRuns = _eventReview.RawVoiceRuns, references = _eventReview.OriginalVoiceRuns, referenceIds = _eventReview.VoiceReferenceIds }, new JsonSerializerOptions { WriteIndented = true }) :
                _instrumentHistory.TryGetValue(id, out var history) ? JsonSerializer.Serialize(history, new JsonSerializerOptions { WriteIndented = true }) : "Sem execução original disponível.";
        var choices = _rows.ToDictionary(r => r.Track.Id, r => r.Track.Name); choices[MasterReviewId] = "Acordes da mixagem";
        var title = (_maestroContext?.Title ?? "Sessão") + " · " + (index < 0 ? "Acordes da mixagem" : _rows[index].Track.Name);
        var dialog = new MusicEventReviewWindow(title, review, _karaokeDoc, originals, selectedTime,
            time => generation == _packageLoadGeneration && ReviewToTimeline(id, time) is double timeline ? (_vocalsTrackIndex >= 0 ? _mixer.GetTiming(_vocalsTrackIndex).ToSource(timeline) : timeline) : null,
            async (kind, owner, token) => { var result = await ReanalyzeReviewAsync(id, kind, owner, token); return result is null ? null : WithReviewWords(id, result); }, _eventReview.Revisions.GetValueOrDefault(id) ?? [], selectedEventId, choices, ValidateReviewDraft) { Owner = DialogOwner, ShowActivated = !_selectingFromScore };
        dialog.ConfigureLyricToReview(time => generation == _packageLoadGeneration ? LyricToReview(id, time, dialog.Result.TimeBase) : null);
        var display = TrackDisplaySettings(id);
        dialog.RestoreLayout(_viewLayout, "editor:" + id);
        dialog.ConfigureSnap(()=>ReviewSnapGrid(id,dialog.Result.TimeBase),()=>ReviewLyricBoundaries(id,dialog.Result.TimeBase));
        dialog.ConfigureSyllables(()=>ReviewSyllables(id,dialog.Result.TimeBase));
        dialog.TryApplyDisplaySettings(display);
        _eventEditors[id] = dialog;
        dialog.DraftChanged += MarkPackageChanged;
        dialog.LeadSheetRequested += OpenReviewedLeadSheet;
        dialog.ReloadWordsRequested += () => { if (generation == _packageLoadGeneration && !_closed) dialog.ReplaceWords(WithReviewWords(id, dialog.GetDraft(), force: true), _karaokeDoc); };
        dialog.DisplaySettingsChanged += settings => { if (generation == _packageLoadGeneration && !_closed) SetTrackDisplaySettings(id, settings, dialog); };
        dialog.PresetSaved += preset =>
        {
            if (generation != _packageLoadGeneration || _closed) return;
            _viewLayout.Presets[preset.Id] = preset.Clone();
            foreach (var open in _eventEditors.Values) open.SetAvailablePresets(_viewLayout.Presets.Values);
        };
        dialog.Applied += draft =>
        {
            if (generation != _packageLoadGeneration || _closed) { dialog.InvalidateContext(); return; }
            CommitEventReview(draft); _eventReview.Drafts.Remove(id); dialog.AcceptApplied(_eventReview.Tracks[id]); dialog.UpdateLyricsContext(_karaokeDoc); _ = RefreshLeadSheetPreviewsAsync();
        };
        dialog.PrepareReviewRequested += () =>
        {
            var draft = dialog.GetDraft();
            if (draft.WordsIncluded && !MusicEventReview.MatchesLyricsRevision(draft.SourceLyricsRevision, _karaokeDoc))
            {
                if (dialog.HasEditedWords()) throw new FormatException("A letra mudou e há palavras editadas neste rascunho. Suas alterações foram mantidas; confira ou recarregue as palavras antes de aplicar.");
                dialog.ReplaceWords(WithReviewWords(id, draft, force: true), _karaokeDoc);
            }
        };
        dialog.TrackRequested += next =>
        {
            if (generation != _packageLoadGeneration || _closed) return;
            StoreEditorDraft(id, dialog.GetDraft()); dialog.CaptureLayout(_viewLayout, "editor:" + id);
            var left = dialog.Left; var top = dialog.Top; var width = dialog.Width; var height = dialog.Height;
            OpenEventReview(next);
            if (_eventEditors.TryGetValue(next, out var target) && target != dialog)
            { target.Left = left; target.Top = top; target.Width = width; target.Height = height; dialog.Hide(); target.Activate(); }
        };
        dialog.Closed += (_, _) =>
        {
            if (_eventEditors.GetValueOrDefault(id) == dialog) _eventEditors.Remove(id);
            if (generation == _packageLoadGeneration && !_closed) { StoreEditorDraft(id, dialog.GetDraft()); dialog.CaptureLayout(_viewLayout, "editor:" + id); }
        };
        if (index >= 0) dialog.SetAudioPath(_rows[index].Track.Path);
        else if (review.TimeBase == "source" && _vocalsTrackIndex >= 0) dialog.SetAudioPath(_rows[_vocalsTrackIndex].Track.Path);
        else dialog.LoadWaveform(async token =>
        {
            var snapshot = CapturePackageSession(); var temporary = Path.Combine(Path.GetTempPath(), "panda-review-wave-" + Guid.NewGuid().ToString("N") + ".wav");
            try { return await Task.Run(() => { StemMixdown.Export(snapshot, temporary, token); return StemWaveform.Read(temporary, 2048, token); }, token); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        });
        dialog.ConfigureTransport(async (time, timeBase) =>
        {
            if (generation != _packageLoadGeneration || _closed) return;
            var trackIndex = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == id);
            var timeline = timeBase == "timeline" || trackIndex < 0 ? time : _mixer.GetTiming(trackIndex).ToTimeline(time);
            if (timeline is double target) { SeekToKaraokePosition(target); await ChangePlaybackAsync(target); }
        }, () => ChangePlaybackAsync(null), timeBase =>
        {
            if (generation != _packageLoadGeneration || _closed) return (null, false);
            var timeline = CurrentKaraokeTimelinePosition(); var trackIndex = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == id);
            return (timeBase == "timeline" || trackIndex < 0 ? timeline : _mixer.GetTiming(trackIndex).ToSource(timeline), _playingRequested);
        });
        dialog.ConfigureLyricsPreview(draft => generation == _packageLoadGeneration && !_closed ? BuildReviewWordDocument(draft) ?? _karaokeDoc : null);
        dialog.ConfigureSeekTransport((time, timeBase) =>
        {
            if (generation != _packageLoadGeneration || _closed) return;
            var trackIndex = id == MasterReviewId ? _vocalsTrackIndex : Array.FindIndex(_rows, r => r.Track.Id == id);
            var timeline = timeBase == "timeline" || trackIndex < 0 ? time : _mixer.GetTiming(trackIndex).ToTimeline(time);
            if (timeline is double target) SeekToKaraokePosition(target);
        });
        dialog.Show();
    }
    private void StoreEditorDraft(string id, TrackEventReview draft)
    {
        if (_eventReview.Tracks.TryGetValue(id, out var applied) && applied.AnalysisId == draft.AnalysisId && applied.TimeBase == draft.TimeBase &&
            JsonSerializer.Serialize(applied.Events) == JsonSerializer.Serialize(draft.Events)) _eventReview.Drafts.Remove(id);
        else _eventReview.Drafts[id] = draft;
    }
    private void CaptureEditorDrafts()
    {
        foreach (var (id, editor) in _eventEditors) StoreEditorDraft(id, editor.GetDraft());
    }
    private void InvalidateEventEditors()
    {
        foreach (var editor in _eventEditors.Values) editor.InvalidateContext();
        _eventEditors.Clear();
    }

    private void ValidateReviewDraft(TrackEventReview draft)
    {
        MusicEventReview.Validate(draft);
        BuildReviewWordDocument(draft);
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

            if (voiceNotes.Sum(e => (e.End - e.Start) / step + 1) > 1_000_000) throw new FormatException("Revisão vocal muito extensa.");
        }
    }
    private void CommitEventReview(TrackEventReview draft)
    {
        ValidateReviewDraft(draft);
        var editedLyrics = BuildReviewWordDocument(draft);
        var undo = _restoringMusicHistory ? null : CaptureMusicEdit();
        var step = _vocalPitchRef?.StepSeconds ?? _detectionSettings.VocalStepSeconds;
        if (!double.IsFinite(step) || step <= 0) step = _detectionSettings.VocalStepSeconds;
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
            var orderedNotes = draft.Events.Where(e => e.Kind == "note").OrderBy(e => e.Start).ToArray();
            var monophonic = !orderedNotes.Zip(orderedNotes.Skip(1)).Any(pair => pair.Second.Start < pair.First.End - 0.000001);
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
            if (monophonic)
            {
                var source = _mixer.CaptureSession(0, true, 200, "default").Tracks[_vocalsTrackIndex].Source!;
                _vocalPitchRef = new("1.0", _vocalPitchRef?.Engine ?? "manual",
                    (double)source.Frames / source.SampleRate, step, points.OrderBy(p => p.TimeSeconds).ToArray(), true, _vocalPitchRef?.SourceSha256);
            }
            _vocalScoring.Reset(); _sungTrail.Clear(); UpdateKaraokeDisplayForPosition(PositionSlider.Value);
        }
        if (editedLyrics is not null)
        {
            _eventReview.OriginalLyrics ??= _karaokeDoc; ApplyKaraokeDocument(editedLyrics, "Palavras e tempos atualizados pela revisão.");
            foreach (var note in draft.Events.Where(e => e.Kind != "word" && e.LyricsRevision is not null)) note.Reviewed = false;
            _eventReview.Tracks[draft.TrackId] = WithReviewWords(draft.TrackId, draft, force: true);
        }
        RefreshEventOverlays(); MarkPackageChanged();
        if (undo is not null) { undo.Session.Review.Drafts.Remove(draft.TrackId); RecordMusicEdit(undo); }
    }

    private async Task<TrackEventReview?> ReanalyzeReviewAsync(string id, string kind, Window owner, CancellationToken token)
    {
        var config = new KaraokeDetectionSettingsWindow(_detectionSettings) { Owner = owner };
        if (config.ShowDialog() != true) return null;
        _detectionSettings = config.Result; SyncVocalMelodyFitBox(); MarkPackageChanged(); var generation = _packageLoadGeneration;
        TrackEventReview replacement;
        if (id == MasterReviewId)
        {
            if (kind != "chords") throw new InvalidOperationException("Selecione uma trilha para analisar notas ou ritmo.");
            var payload = await KaraokeChordAnalyzer.AnalyzeAsync(CapturePackageSession(), token, settings: _detectionSettings);
            token.ThrowIfCancellationRequested(); if (generation != _packageLoadGeneration) throw new OperationCanceledException();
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
                var detected = await VocalPitchAnalyzer.LearnDetailedAsync(_rows[index].Track.Path, token, _detectionSettings);
                token.ThrowIfCancellationRequested(); if (generation != _packageLoadGeneration) throw new OperationCanceledException();
                var original = detected.Reference; var rawId = RecordRawVoice(id, detected);
                ArchiveVoiceOriginal(original); replacement = MusicEventReview.FromVoice(id, original);
                MusicEventReview.ApplyVocalMelodyOptions(replacement, _karaokeDoc, _detectionSettings.VocalMonophonicNoOverlap,
                    _detectionSettings.FitVocalNotesToLyrics, t => LyricToReview(id, t, replacement.TimeBase));
                SuggestVoiceLinks(replacement);
                replacement.AnalysisId = rawId; foreach (var item in replacement.Events) item.SourceAnalysisId = rawId;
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
        InvalidatePitchCanvas();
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
            tempoBpm = ReviewedTempo(track, onlyReviewed),
            events = track.Events.Where(e => (!onlyReviewed || e.Reviewed && !track.Stale) && (!onlyReviewed || e.LyricsRevision is null || MusicEventReview.MatchesLyricsRevision(e.LyricsRevision, _karaokeDoc)))
                .Select(item => new { item, range = ReviewedTimelineRange(track, item) }).Select(value => new { value.item, start = value.range.Start, end = value.range.End })
                .Where(value => value.start.HasValue && value.end > value.start)
                .OrderBy(value => value.start).Select(value => new { id = value.item.Id, kind = value.item.Kind, start = value.start, end = value.end,
                    label = value.item.Kind == "chord" ? DisplayChord(value.item.Label) : value.item.Label, midi = value.item.Midi, sourceAnalysisId = value.item.SourceAnalysisId,
                    mergedFrom = value.item.MergedFrom, sourceWordId = value.item.SourceWordId, joinWithPrevious = value.item.JoinWithPrevious, sourceStart = value.item.Start, sourceEnd = value.item.End, reviewed = value.item.Reviewed,
                    lyric = new { scope = value.item.LyricScope, text = value.item.LyricText, line = value.item.LineIndex, word = value.item.WordIndex,
                        characterStart = value.item.CharacterStart, characterLength = value.item.CharacterLength, revision = value.item.LyricsRevision,
                        stale = value.item.LyricsRevision is not null && !MusicEventReview.MatchesLyricsRevision(value.item.LyricsRevision, _karaokeDoc) } }).ToArray()
        }).ToArray();
        double? LyricTime(double source) => _vocalsTrackIndex < 0 ? source : _mixer.GetTiming(_vocalsTrackIndex).ToTimeline(Math.Clamp(source, _mixer.GetTiming(_vocalsTrackIndex).Start, _mixer.GetTiming(_vocalsTrackIndex).End), includeEnd: true);
        var lyricLines = _karaokeDoc?.Lines.Select((line, index) => new { id = index, start = LyricTime(line.Start), end = LyricTime(line.End), text = line.Text,
            words = line.Words.Select((word, wi) => new { id = wi, start = LyricTime(word.Start), end = LyricTime(word.End), text = word.Text }).Where(w => w.end > w.start).ToArray() }).Where(l => l.end > l.start).ToArray();
        return JsonSerializer.Serialize(new { format = "panda-reviewed-chart", schemaVersion = "1.0.0-draft", timeBase = "timeline", timeUnit = "seconds",
            onlyReviewed, lyricsRevision = revision, synchronizationOffsetMs = _karaokeOffsetMs, tracks,
            lyrics = lyricLines, lyricsDraftPending = _karaokeDoc is not null && KaraokeEditorBox.Text != KaraokeSynchronizer.BuildEditableText(_karaokeDoc),
            sections = _songPartsStale ? null : _songParts, sectionsStale = _songPartsStale,
            notation = new { target = "lead-sheet", status = "requires-meter-and-quantization-review" },
            originalData = "Preservado separadamente no .panda e na recuperação das abas; este arquivo contém a projeção revisada." }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    }
    private double? ReviewedTempo(TrackEventReview track, bool approved)
    {
        var times = track.Events.Where(e => e.Kind == "beat" && (!approved || e.Reviewed && !track.Stale))
            .Select(e => ReviewedTimelineRange(track, e).Start).Where(t => t.HasValue).Select(t => t!.Value).Order().ToArray();
        var intervals = times.Zip(times.Skip(1), (a, b) => b - a).Where(d => d > 0).Order().ToArray();
        return intervals.Length == 0 ? null : Math.Round(60 / intervals[intervals.Length / 2], 2);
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
