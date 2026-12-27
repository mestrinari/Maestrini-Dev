using System.Windows;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private ReviewedLeadSheetSource CaptureLeadSheetSource(string voiceId, string harmonyId)
    {
        var warnings = new List<string>(); var events = new List<MusicReviewEvent>(); var revision = MusicEventReview.LyricsRevision(_karaokeDoc);
        TrackEventReview Read(string id) => _eventEditors.TryGetValue(id, out var editor) ? editor.GetDraft() : EnsureEventReview(id);
        void Add(string id, params string[] kinds)
        {
            var review = Read(id);
            var pending = review.Events.Count(e => !e.Reviewed && kinds.Contains(e.Kind));
            if (pending > 0) warnings.Add($"{pending} evento(s) não revisado(s) da trilha foram excluídos.");
            if (review.Stale) { warnings.Add("Uma análise desatualizada foi excluída. Revise os eventos novamente."); return; }
            foreach (var item in review.Events.Where(e => e.Reviewed && kinds.Contains(e.Kind)))
            {
                if (item.LyricsRevision is not null && item.LyricsRevision != revision) { warnings.Add("Vínculos antigos da letra foram excluídos."); continue; }
                var range = ReviewedTimelineRange(review, item); if (range.Start is not double start || range.End <= range.Start) continue;
                var copy = item.Clone(); copy.Start = start; copy.End = range.End!.Value; if (copy.Kind == "chord") copy.Label = DisplayChord(copy.Label); events.Add(copy);
            }
        }
        if (_rows.Any(r => r.Track.Id == voiceId)) Add(voiceId, "note", "word", "beat");
        if (harmonyId == MasterReviewId || _rows.Any(r => r.Track.Id == harmonyId)) Add(harmonyId, "chord", "beat");
        return new(events.DistinctBy(e => e.Id).ToArray(), warnings);
    }
    private void LeadSheet_Click(object sender, RoutedEventArgs e) => OpenReviewedLeadSheet();
    private void OpenReviewedLeadSheet()
    { try { CreateReviewedLeadSheetWindow()?.Show(); } catch (Exception error) when (error is FormatException or InvalidOperationException) { KaraokeStatusText.Text = error.Message; } }
    private ReviewedLeadSheetWindow? CreateReviewedLeadSheetWindow()
    {
        if (_rows.Length == 0) { KaraokeStatusText.Text = "Abra uma música e revise os eventos antes de gerar."; return null; }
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
        return window;
    }
}
