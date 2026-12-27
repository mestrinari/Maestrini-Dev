using System.IO;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokeChordAnalyzer
{
    internal static async Task<MusicTutorSessionPayload> AnalyzeAsync(StemMixerSession session, CancellationToken token,
        Func<string, CancellationToken, Task<MusicAnalysisResult>>? detector = null, IProgress<string>? progress = null,
        KaraokeDetectionSettings? settings = null)
    {
        settings = (settings ?? session.Detection ?? new()).Validate();
        var path = Path.Combine(Path.GetTempPath(), $"panda-chords-{Guid.NewGuid():N}.wav");
        try
        {
            progress?.Report("Preparando a mixagem para analisar os acordes…");
            await Task.Run(() => StemMixdown.Export(session, path, token, encoding: StemMixdown.Encoding.Pcm16, normalizeDb: -3), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            progress?.Report($"Analisando acordes com {settings.ChordEngine} no WSL…");
            var analysis = await (detector is null
                ? WslMusicAnalysisService.AnalyzeWavAsync(path, settings.ChordOptions, token)
                : detector(path, token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var payload = MusicSessionSummarizer.BuildPayload(analysis, minChordDurationSeconds: settings.MinimumChordSeconds,
                mergeConsecutiveChords: settings.MergeChords);
            if (payload.Harmony is null) throw new InvalidDataException("O detector não retornou uma análise de acordes válida.");
            return payload;
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
