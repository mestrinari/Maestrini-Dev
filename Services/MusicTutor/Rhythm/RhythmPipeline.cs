using System.IO;
using System.Text.Json;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class RhythmPipeline(StageArtifactStore store)
{
    internal async Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)> AnalyzeAsync(
        string path, string checkpoint, BeatSource source, CancellationToken token)
    {
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        var tracker = new BeatTrackingService(store, new BeatThisWorker());
        var (beats, cacheHit) = await tracker.TrackAsync(audio, checkpoint, source, token).ConfigureAwait(false);

        IReadOnlyDictionary<double, PulseSubdivision>? subdivisions = null;
        string? warning = null;
        if (SubdivisionEvidence.NeedsEvidence(beats))
        {
            try
            {
                var artifact = await new OnsetDetectionService(store).DetectAsync(audio, token).ConfigureAwait(false);
                var json = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
                subdivisions = SubdivisionEvidence.Classify(beats, OnsetDetectionService.Parse(json));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException or JsonException or PetProcessExitException)
            {
                warning = $"Subdivisão rítmica indisponível: {error.Message}";
            }
        }

        token.ThrowIfCancellationRequested();
        return (RhythmAnalyzer.Analyze(beats, subdivisions), cacheHit, warning);
    }
}
