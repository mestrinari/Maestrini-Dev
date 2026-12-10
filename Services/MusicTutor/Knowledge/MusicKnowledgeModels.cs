namespace MaestriniDev.Services.MusicTutor.Knowledge;

public enum MusicChunkKind
{
    SongProfile,
    SectionSummary,
    MeasureWindow,
    ExperimentDiff,
    UserAnnotation
}

public sealed record SongUserNote(
    string NoteId,
    DateTimeOffset CreatedAtUtc,
    string Text,
    double? StartSeconds = null,
    double? EndSeconds = null);

public sealed record KnowledgeSongEntry(
    string SongId,
    string Title,
    string PrimaryAudioSha256,
    string PrimaryFileName,
    double DurationSeconds,
    string? EstimatedKey,
    string? PrimaryMeter,
    double? AverageBpm,
    double? IntegratedLufs,
    double? SamplePeakDbfs,
    string[] LinkedAudioHashes,
    int RunCount,
    int ChunkCount,
    int EmbeddedChunkCount,
    string? EmbeddingModel,
    int EmbeddingDimensions,
    long DiskBytes,
    DateTimeOffset UpdatedAtUtc,
    SongUserNote[] UserNotes)
{
    public string[] DeletedRunIds { get; init; } = [];

    public string DisplayLine =>
        $"{Title} · {(EstimatedKey ?? "Tom ?")} · {RunCount} run(s) · {ChunkCount} chunk(s)" +
        (EmbeddedChunkCount > 0 ? $" · {EmbeddedChunkCount} vet." : " · léxico");
}

public sealed record MusicKnowledgeChunk(
    string ChunkId,
    string SongId,
    string SongTitle,
    MusicChunkKind Kind,
    string? RunId,
    string? SectionLabel,
    int? MeasureStart,
    int? MeasureEnd,
    double StartSeconds,
    double EndSeconds,
    string Header,
    string Text,
    string[] Keywords,
    int TokenEstimate)
{
    public string MeasureSpanLabel =>
        MeasureStart is int ms && MeasureEnd is int me
            ? (ms == me ? $"Comp. {ms}" : $"Comp. {ms}–{me}")
            : "Geral";

    public string TimeSpanLabel => $"{StartSeconds:F1}s–{EndSeconds:F1}s";
}

internal sealed record SongChunkVector(string ChunkId, float[] Vector);

internal sealed record SongEmbeddingBundle(
    string Model,
    int Dimensions,
    DateTimeOffset UpdatedAtUtc,
    SongChunkVector[] Vectors);

