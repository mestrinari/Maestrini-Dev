using System.IO;
using System.Text.Json;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class RhythmPipeline(StageArtifactStore store)
{
    internal Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)> AnalyzeAsync(
        string path, string checkpoint, BeatSource source, CancellationToken token) =>
        AnalyzeAsync(path, checkpoint, source, null, token);

    internal async Task<(RhythmAnalysis Analysis, bool Cached, string? Warning)> AnalyzeAsync(
        string path, string checkpoint, BeatSource source, RhythmPipelineParameters? parameters, CancellationToken token)
    {
        var audio = await new CanonicalAudioNormalizer(store).NormalizeAsync(path, token).ConfigureAwait(false);
        var tracker = new BeatTrackingService(store, new BeatThisWorker());
        var (beats, cacheHit) = await tracker.TrackAsync(audio, checkpoint, source, parameters?.BeatThis, token).ConfigureAwait(false);

        IReadOnlyDictionary<double, PulseSubdivision>? subdivisions = null;
        var warnings = new List<string>();
        if (SubdivisionEvidence.NeedsEvidence(beats))
        {
            try
            {
                var artifact = await new OnsetDetectionService(store).DetectAsync(audio, parameters?.Onsets, token).ConfigureAwait(false);
                var json = await File.ReadAllTextAsync(artifact.Path, token).ConfigureAwait(false);
                subdivisions = SubdivisionEvidence.Classify(beats, OnsetDetectionService.Parse(json));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException or JsonException or PetProcessExitException or InvalidOperationException or UnauthorizedAccessException)
            {
                warnings.Add($"Subdivisão rítmica indisponível: {error.Message}");
            }
        }

        int[] changePoints = [];
        try
        {
            var curve = RhythmAnalyzer.EstimateTempoCurve(beats.Beats);
            changePoints = await TempoChangeService.ProposeAsync(beats.Beats, curve, parameters?.Tempo, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException or JsonException or PetProcessExitException or InvalidOperationException or UnauthorizedAccessException)
        {
            warnings.Add($"Segmentação de andamento indisponível: {error.Message}");
        }

        token.ThrowIfCancellationRequested();
        var warning = warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
        return (RhythmAnalyzer.Analyze(beats, subdivisions, changePoints, parameters?.Tempo?.FixedPulsesPerBar,
            parameters?.Tempo?.MinimumSegmentIntervals), cacheHit, warning);
    }
}
