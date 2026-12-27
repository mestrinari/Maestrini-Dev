using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MaestriniDev.Services.MusicTutor;

internal static class KaraokeChordAnalyzer
{
    internal static StemMixerSession ApplyMixPolicy(StemMixerSession session, string policy)
    {
        if (policy is not ("audible" or "all_enabled"))
            throw new FormatException("Política de entrada da mixagem inválida.");
        return policy == "all_enabled"
            ? session with { Tracks = session.Tracks.Select(t => t with { Muted = false, Solo = false }).ToArray() }
            : session;
    }

    internal static JsonElement DescribeEffectiveMix(StemMixerSession session, string policy, string? renderedWavSha256 = null, double chordOffsetMs = 0)
    {
        var effective = ApplyMixPolicy(session, policy);
        var anySolo = effective.Tracks.Any(t => t.Enabled && t.Solo);
        var tracks = effective.Tracks.Select(t => new
        {
            id = t.TrackId,
            name = t.Name,
            enabled = t.Enabled,
            muted = t.Muted,
            solo = t.Solo,
            activeInMix = t.Enabled && (anySolo ? t.Solo : !t.Muted),
            volumeDb = Math.Round(t.VolumeDb, 2),
            pan = Math.Round(t.Pan, 2),
            trimStart = t.TrimStart,
            trimEnd = t.TrimEnd,
            offset = t.Offset
        }).ToArray();
        var identityBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            policy,
            masterDb = Math.Round(effective.MasterDb, 2),
            tracks
        });
        var mixIdentitySha256 = Convert.ToHexStringLower(SHA256.HashData(identityBytes));
        return JsonSerializer.SerializeToElement(new
        {
            policy,
            mixIdentitySha256,
            renderedWavSha256,
            chordOffsetMs,
            masterDb = Math.Round(effective.MasterDb, 2),
            activeTrackCount = tracks.Count(t => t.activeInMix),
            trackCount = tracks.Length,
            tracks
        });
    }

    internal static async Task<MusicTutorSessionPayload> AnalyzeAsync(StemMixerSession session, CancellationToken token,
        Func<string, CancellationToken, Task<MusicAnalysisResult>>? detector = null, IProgress<string>? progress = null,
        KaraokeDetectionSettings? settings = null)
        => (await AnalyzeDetailedAsync(session, token, detector, progress, settings).ConfigureAwait(false)).Payload;

    internal static async Task<(MusicTutorSessionPayload Payload, JsonElement EffectiveMix)> AnalyzeDetailedAsync(
        StemMixerSession session, CancellationToken token,
        Func<string, CancellationToken, Task<MusicAnalysisResult>>? detector = null, IProgress<string>? progress = null,
        KaraokeDetectionSettings? settings = null)
    {
        settings = (settings ?? session.Detection ?? new()).Validate();
        var effectiveSession = ApplyMixPolicy(session, settings.MixPolicy);
        var path = Path.Combine(Path.GetTempPath(), $"panda-chords-{Guid.NewGuid():N}.wav");
        try
        {
            progress?.Report("Preparando a mixagem para analisar os acordes…");
            await Task.Run(() => StemMixdown.Export(effectiveSession, path, token, encoding: StemMixdown.Encoding.Pcm16, normalizeDb: -3), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var renderedSha256 = await Rhythm.StageArtifactStore.HashFileAsync(path, token).ConfigureAwait(false);
            progress?.Report($"Analisando acordes com {settings.ChordEngine} no WSL…");
            var analysis = await (detector is null
                ? WslMusicAnalysisService.AnalyzeWavAsync(path, settings.ChordOptions, token)
                : detector(path, token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var payload = MusicSessionSummarizer.BuildPayload(analysis, minChordDurationSeconds: settings.MinimumChordSeconds,
                mergeConsecutiveChords: settings.MergeChords);
            if (payload.Harmony is null) throw new InvalidDataException("O detector não retornou uma análise de acordes válida.");
            if (settings.ChordOffsetMs != 0)
            {
                var shift = settings.ChordOffsetMs / 1000;
                var chords = payload.Harmony.Chords.Select(chord => chord with
                {
                    StartSeconds = Math.Clamp(chord.StartSeconds + shift, 0, analysis.DurationSeconds),
                    EndSeconds = Math.Clamp(chord.EndSeconds + shift, 0, analysis.DurationSeconds)
                }).Where(chord => chord.EndSeconds > chord.StartSeconds).ToArray();
                payload = payload with { Harmony = payload.Harmony with { Chords = chords } };
            }
            return (payload, DescribeEffectiveMix(session, settings.MixPolicy, renderedSha256, settings.ChordOffsetMs));
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
