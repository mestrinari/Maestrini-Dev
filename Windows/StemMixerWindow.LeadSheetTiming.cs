using System.Text.Json;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private (double Bpm, double Origin)? DetectLeadSheetTiming(string? voiceId = null)
    {
        var candidates = new List<(string Id, double[] Beats, double[] Downbeats)>();
        foreach (var row in _rows)
        {
            double? Timeline(double time) => _mixer.GetTiming(row.Index).ToTimeline(time, true);
            var beats = Array.Empty<double>(); var down = Array.Empty<double>();
            if (_instrumentAnalyses.TryGetValue(row.Track.Id, out var analysis) && analysis.TryGetProperty("results", out var results) && results.TryGetProperty("rhythm", out var rhythm) && rhythm.TryGetProperty("result", out var data))
            {
                double[] Read(string upper, string lower) => (data.TryGetProperty(upper, out var values) || data.TryGetProperty(lower, out values)) && values.ValueKind == JsonValueKind.Array
                    ? values.EnumerateArray().Select(v => Timeline(v.GetDouble())).Where(t => t.HasValue).Select(t => t!.Value).Distinct().Order().ToArray() : [];
                beats = Read("Beats", "beats"); down = Read("Downbeats", "downbeats");
            }
            if (beats.Length < 3)
            {
                var review = _eventEditors.TryGetValue(row.Track.Id, out var editor) ? editor.GetDraft() : _eventReview.Drafts.GetValueOrDefault(row.Track.Id) ?? _eventReview.Tracks.GetValueOrDefault(row.Track.Id);
                if (review is not null) beats = review.Events.Where(e => e.Kind == "beat").Select(e => review.TimeBase == "timeline" ? (double?)e.Start : Timeline(e.Start)).Where(t => t.HasValue).Select(t => t!.Value).Distinct().Order().ToArray();
            }
            if (beats.Length >= 3) candidates.Add((row.Track.Id, beats, down));
        }
        var best = candidates.OrderByDescending(c => _rows.Any(r => r.Track.Id == c.Id && (r.Track.Name.Contains("drum", StringComparison.OrdinalIgnoreCase) || r.Track.Name.Contains("bateria", StringComparison.OrdinalIgnoreCase)))).ThenByDescending(c => c.Beats.Length).FirstOrDefault();
        if (best.Beats is null) return null;
        var intervals = best.Beats.Zip(best.Beats.Skip(1), (a, b) => b - a).Where(d => d >= 0.15 && d <= 3).Order().ToArray();
        if (intervals.Length == 0) return null;
        var bpm = Math.Clamp(60 / intervals[intervals.Length / 2], 20, 400);
        var anchor = best.Downbeats.FirstOrDefault(best.Beats[0]);
        voiceId ??= _viewLayout.LeadSheet?.VoiceTrackId ?? (_vocalsTrackIndex >= 0 ? _rows[_vocalsTrackIndex].Track.Id : _rows.FirstOrDefault()?.Track.Id);
        var earliest = anchor;
        if (voiceId is not null)
        {
            var review = _eventEditors.TryGetValue(voiceId, out var editor) ? editor.GetDraft() : _eventReview.Drafts.GetValueOrDefault(voiceId) ?? _eventReview.Tracks.GetValueOrDefault(voiceId);
            if (review is not null) earliest = review.Events.Where(e => e.Kind is "note" or "word").Select(e => ReviewedTimelineRange(review, e).Start).Where(t => t.HasValue).Select(t => t!.Value).DefaultIfEmpty(anchor).Min();
        }
        var options = _viewLayout.LeadSheet;
        var measure = 60 / bpm * (options?.Numerator ?? 4) * 4 / (options?.Denominator ?? 4);
        var origin = Math.Max(0, anchor - Math.Ceiling(Math.Max(0, anchor - earliest) / measure) * measure);
        return (Math.Round(bpm, 3), Math.Round(origin, 3));
    }
    private void UpdateDetectedLeadSheetTiming()
    {
        if (_rows.Length == 0 || _viewLayout.LeadSheet?.TimingManual == true || DetectLeadSheetTiming() is not { } grid) return;
        var context = BuildMaestroContext();
        var options = _viewLayout.LeadSheet ?? new ReviewedLeadSheetOptions(context.Title, context.Artist, VoiceTrackId: _rows[Math.Max(0, _vocalsTrackIndex)].Track.Id);
        _viewLayout.LeadSheet = options with { Bpm = grid.Bpm, OriginSeconds = grid.Origin, TimingManual = false };
        foreach (var preview in _leadSheetWindows.ToArray()) preview.ApplyDetectedTiming(grid.Bpm, grid.Origin);
    }
}
