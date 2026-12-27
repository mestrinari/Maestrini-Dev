using System.Windows;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private readonly List<ReviewedLeadSheetWindow> _leadSheetWindows=[];
    private async Task RefreshLeadSheetPreviewsAsync(ReviewedLeadSheetWindow? except=null)
    {
        foreach(var preview in _leadSheetWindows.ToArray())
            if(preview!=except)await preview.RefreshSessionPreviewAsync();
    }
    private ReviewedLeadSheetSource CaptureLeadSheetSource(string voiceId, string harmonyId)
    {
        var warnings = new List<string>(); var events = new List<MusicReviewEvent>();
        var isCurrentLyric = MusicEventReview.CreateLyricsRevisionMatcher(_karaokeDoc);
        TrackEventReview Read(string id) => _eventEditors.TryGetValue(id, out var editor) ? editor.GetDraft() : _eventReview.Drafts.GetValueOrDefault(id) ?? WithReviewWords(id, EnsureEventReview(id));
        void Add(TrackEventReview review, params string[] kinds)
        {
            var id = review.TrackId;
            var pending = review.Events.Count(e => !e.Reviewed && kinds.Contains(e.Kind));
            if (pending > 0) warnings.Add($"{pending} evento(s) não revisado(s) da trilha foram excluídos.");
            if (review.Stale) { warnings.Add("Uma análise desatualizada foi excluída. Revise os eventos novamente."); return; }
            foreach (var item in review.Events.Where(e => e.Reviewed && kinds.Contains(e.Kind)))
            {
                if (item.Kind != "note" && item.LyricsRevision is not null && !isCurrentLyric(item.LyricsRevision)) { warnings.Add("Vínculos antigos da letra foram excluídos."); continue; }
                var range = ReviewedTimelineRange(review, item); if (range.Start is not double start || range.End <= range.Start) continue;
                var copy = item.Clone(); if (copy.Kind == "note" && copy.LyricsRevision is not null && !isCurrentLyric(copy.LyricsRevision)) { copy.LyricText = ""; copy.LyricsRevision = null; warnings.Add("Notas preservadas; vínculos antigos da letra não foram usados na partitura."); } copy.Start = start; copy.End = range.End!.Value;
                if(copy.LyricStart is null&&copy.LyricScope is "syllable" or "letter"&&copy.LineIndex is int li&&copy.WordIndex is int wi&&_karaokeDoc is not null&&li>=0&&li<_karaokeDoc.Lines.Count&&wi>=0&&wi<_karaokeDoc.Lines[li].Words.Count)
                {
                    var syllable=_karaokeDoc.Lines[li].Words[wi].Syllables?.FirstOrDefault(s=>s.CharacterStart==copy.CharacterStart&&s.CharacterLength==copy.CharacterLength);
                    if(syllable is not null){copy.LyricStart=LyricToReview(id,syllable.Start,review.TimeBase);copy.LyricEnd=LyricToReview(id,syllable.End,review.TimeBase);}
                }
                if(copy.LyricStart is double ls&&copy.LyricEnd is double le){var linked=copy.Clone();linked.Start=ls;linked.End=le;var timing=ReviewedTimelineRange(review,linked);copy.LyricStart=timing.Start;copy.LyricEnd=timing.End;}
                 if (copy.Kind == "chord") copy.Label = DisplayChord(copy.Label); events.Add(copy);
            }
        }
        if (_rows.Any(r => r.Track.Id == voiceId))
        {
            var voiceReview = Read(voiceId);
            Add(voiceReview, "note", "word", "beat");
            if (voiceId == _rows.ElementAtOrDefault(_vocalsTrackIndex)?.Track.Id &&
                VocalCoverageWarning(voiceId, voiceReview, approvedOnly: true) is { Length: > 0 } coverage)
                warnings.Add(coverage.TrimStart());
        }
        if (harmonyId == MasterReviewId || _rows.Any(r => r.Track.Id == harmonyId)) Add(Read(harmonyId), "chord", "beat");
        return new(events.DistinctBy(e => e.Id).ToArray(), warnings);
    }
    private void LeadSheet_Click(object sender, RoutedEventArgs e) => OpenReviewedLeadSheet();
    private void OpenReviewedLeadSheet()
    { try { CreateReviewedLeadSheetWindow()?.Show(); } catch (Exception error) when (error is FormatException or InvalidOperationException) { KaraokeStatusText.Text = error.Message; } }
    private ReviewedLeadSheetWindow? CreateReviewedLeadSheetWindow()
    {
        if (_rows.Length == 0) { KaraokeStatusText.Text = "Abra uma música e revise os eventos antes de gerar."; return null; }
        UpdateDetectedLeadSheetTiming();
        var context = BuildMaestroContext(); var generation = _packageLoadGeneration;
        var voices = _rows.ToDictionary(r => r.Track.Id, r => r.Track.Name); var harmony = new Dictionary<string, string> { [MasterReviewId] = "Acordes da mixagem" };
        foreach (var row in _rows) harmony[row.Track.Id] = row.Track.Name;
        var voiceId = _vocalsTrackIndex >= 0 ? _rows[_vocalsTrackIndex].Track.Id : _rows[0].Track.Id;
        var initial = CaptureLeadSheetSource(voiceId, MasterReviewId);
        var beatTimes = initial.Events.Where(e => e.Kind == "beat").Select(e => e.Start).Distinct().Order().ToArray();
        var intervals = beatTimes.Zip(beatTimes.Skip(1), (a, b) => b - a).Where(d => d > 0).Order().ToArray();
        var bpm = intervals.Length > 0 ? Math.Clamp(60 / intervals[intervals.Length / 2], 20, 400) : 120;
        var options = _viewLayout.LeadSheet ?? new ReviewedLeadSheetOptions(context.Title, context.Artist, bpm, VoiceTrackId: voiceId);
        if (!voices.ContainsKey(options.VoiceTrackId)) options = options with { VoiceTrackId = voiceId };
        if (!harmony.ContainsKey(options.ChordTrackId)) options = options with { ChordTrackId = MasterReviewId };
        var window = new ReviewedLeadSheetWindow(options, voices, harmony,
            (v, h) => { if (_closed || generation != _packageLoadGeneration) throw new InvalidOperationException("A sessão foi substituída. Reabra a prévia."); return CaptureLeadSheetSource(v, h); },
            settings => { if (!_closed && generation == _packageLoadGeneration) { _viewLayout.LeadSheet = settings; MarkPackageChanged(); } }) { Owner = DialogOwner };
        window.ConfigurePlayback(() => !_closed && generation == _packageLoadGeneration ? CurrentKaraokeTimelinePosition() : double.NaN,
            (settings, hit, original) =>
            {
                if (_closed || generation != _packageLoadGeneration) throw new InvalidOperationException("A sessão foi substituída. Atualize a prévia.");
                var latest = CaptureLeadSheetSource(settings.VoiceTrackId,settings.ChordTrackId).Events.FirstOrDefault(e=>e.Id==hit.EventId);
                if(latest is null || latest.Kind!=original.Kind || Math.Abs(latest.Start-original.Start)>0.00001 || Math.Abs(latest.End-original.End)>0.00001 || latest.Label!=original.Label || latest.LyricText!=original.LyricText)
                    throw new InvalidOperationException("O evento foi alterado. Atualize a prévia antes de navegar.");
                var track = latest.Kind=="chord" ? settings.ChordTrackId : settings.VoiceTrackId;
                var host=_sessionHost ?? this; if(_sessionTab is not null && host._sessionTabs is not null) host._sessionTabs.SelectedItem=_sessionTab;
                SeekToKaraokePosition(Math.Clamp(hit.Start,hit.Kind=="lyric"?latest.LyricStart??latest.Start:latest.Start,hit.Kind=="lyric"?latest.LyricEnd??latest.End:latest.End));
                _selectingFromScore=true;
                try { OpenEventReview(track,null,hit.EventId); } finally { _selectingFromScore=false; }
                if(_eventEditors.TryGetValue(track,out var editor)) editor.SelectScoreEvent(hit.EventId);
            });
        _leadSheetWindows.Add(window);
        window.Closed+=(_,_)=>_leadSheetWindows.Remove(window);
        ConfigureScoreEditing(window,generation);
        window.ConfigureSimplification(_viewLayout.ScoreArrangement, (arrangement, settings) =>
        {
            if (_closed || generation != _packageLoadGeneration) throw new InvalidOperationException("A sessão mudou. Reabra a partitura antes de aplicar.");
            _viewLayout.ScoreArrangement = arrangement; _viewLayout.LeadSheet = settings; MarkPackageChanged();
        });
        window.ConfigureDetectedTiming(() => DetectLeadSheetTiming(window.VoiceTrackId));
        window.ConfigureReviewShortcuts(id => OpenEventReview(id));
        return window;
    }
}
