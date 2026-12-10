using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MaestriniDev.Services.PetAi.Knowledge;

public static class PetKnowledgeCollections
{
    public const string Glossary = "glossary";
    public const string Templates = "templates";
    public const string WorkspaceDocs = "workspace_docs";
}

public sealed record PetKnowledgeChunk(
    string Id,
    string Collection,
    string SourceName,
    string SectionTitle,
    string Text,
    string ContentHash,
    float[]? Embedding = null);

public sealed record PetKnowledgeHit(
    PetKnowledgeChunk Chunk,
    double Score,
    string MatchSource);

public sealed class PetKnowledgeDatabase
{
    public int SchemaVersion { get; set; } = 1;
    public string? EmbeddingModel { get; set; }
    [JsonRequired]
    public List<PetKnowledgeChunk> Chunks { get; set; } = new();
    internal (string Path, string? Version)? FileSnapshot { get; set; }
}

