using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class MusicAnalysisReportChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var audio = Path.Combine(root, "stem.wav");
        var destination = Path.Combine(root, "relatorio.json");
        await File.WriteAllTextAsync(audio, "original audio");
        var rhythm = new RhythmAnalysis(2, 10, [new(0.5, true, null)], [], []);
        var structure = new StructureEstimate(2, "msaf-foote", 10, [5])
        {
            Descriptors = [new double[24], new double[24]]
        };
        var loudness = new AudioLoudness(1, 10, -15.5, -3);

        await MusicAnalysisReport.ExportAsync(destination, audio, BeatSource.Hpss, rhythm, structure, loudness, default);
        var previous = await File.ReadAllTextAsync(destination);
        using (var json = JsonDocument.Parse(previous))
        {
            var report = json.RootElement;
            check(report.GetProperty("schemaVersion").GetInt32() == 1 && report.GetProperty("audioFile").GetString() == "stem.wav"
                && !previous.Contains(root, StringComparison.Ordinal), "Analysis reports identify the audio without exposing its local path");
            var exportedRhythm = report.GetProperty("rhythm");
            check(report.GetProperty("beatSource").GetString() == "hpss"
                && exportedRhythm.GetProperty("beats")[0].GetProperty("seconds").GetDouble() == 0.5
                && exportedRhythm.TryGetProperty("tempo", out _) && exportedRhythm.TryGetProperty("meter", out _),
                "Analysis reports include beat source, timestamps, tempo and meter");
            var exportedStructure = report.GetProperty("structure");
            check(exportedStructure.GetProperty("engine").GetString() == "msaf-foote"
                && exportedStructure.GetProperty("sections")[1].GetProperty("group").GetString() == "A"
                && !exportedStructure.TryGetProperty("descriptors", out _),
                "Analysis reports include section groups without worker descriptors");
            check(report.GetProperty("loudness").GetProperty("integratedLufs").GetDouble() == -15.5
                && report.GetProperty("loudness").GetProperty("samplePeakDbfs").GetDouble() == -3,
                "Analysis reports retain loudness and sample peak");
        }

        await RejectAsync<OperationCanceledException>(() => MusicAnalysisReport.ExportAsync(destination, audio,
            BeatSource.Direct, rhythm, null, null, new CancellationToken(true)));
        await RejectAsync<InvalidOperationException>(() => MusicAnalysisReport.ExportAsync(destination, audio,
            BeatSource.Direct, null, null, null, default));
        check(await File.ReadAllTextAsync(destination) == previous && !Directory.EnumerateFiles(root, ".music-report-*").Any(),
            "Canceled and empty exports preserve an existing report");

        await RejectAsync<ArgumentException>(() => MusicAnalysisReport.ExportAsync(destination, audio,
            BeatSource.Direct, null, null, new(1, 10, double.NaN, -3), default));
        check(await File.ReadAllTextAsync(destination) == previous && !Directory.EnumerateFiles(root, ".music-report-*").Any(),
            "A serialization failure removes the temporary file and preserves the previous report");

        await RejectAsync<IOException>(() => MusicAnalysisReport.ExportAsync(audio, audio,
            BeatSource.Direct, rhythm, null, null, default));
        check(await File.ReadAllTextAsync(audio) == "original audio", "An analysis report cannot overwrite the selected audio");

        await MusicAnalysisReport.ExportAsync(destination, audio, BeatSource.Direct, null, null, new(1, 10, null, null), default);
        using var partial = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
        var partialReport = partial.RootElement;
        check(partialReport.TryGetProperty("loudness", out var silence) && !silence.TryGetProperty("integratedLufs", out _)
            && !partialReport.TryGetProperty("rhythm", out _) && !partialReport.TryGetProperty("structure", out _)
            && !partialReport.TryGetProperty("beatSource", out _), "Partial reports distinguish silence from an unmeasured result");
    }

    private static async Task RejectAsync<TException>(Func<Task> export) where TException : Exception
    {
        try { await export(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name} during report export.");
    }
}
