using System.Linq;
using System.Text.Json.Serialization;

namespace MaestriniDev.Models;

public enum TaskNoteStatus
{
    Todo,
    InProgress,
    Completed
}

// Document data only. Window placement and appearance belong to local preferences.
public sealed record TaskNoteDocument
{
    public const int CurrentSchemaVersion = 1;

    [JsonRequired] public int SchemaVersion { get; init; }
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public string Title { get; init; } = "";
    [JsonRequired] public TaskNoteStatus Status { get; init; }
    [JsonRequired] public string Description { get; init; } = "";
    [JsonRequired] public IReadOnlyList<TaskNoteChecklistItem> Checklist { get; init; } = [];
    [JsonRequired] public string Notes { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotesRtf { get; init; }
    [JsonRequired] public IReadOnlyList<TaskNoteExecutionEntry> ExecutionLog { get; init; } = [];
    public IReadOnlyList<TaskNoteImageLink> Images { get; init; } = [];
    [JsonRequired] public DateTimeOffset CreatedAt { get; init; }
    [JsonRequired] public DateTimeOffset UpdatedAt { get; init; }
    [JsonRequired] public DateTimeOffset? CompletedAt { get; init; }

    [JsonIgnore] public int CompletedChecklistCount => Checklist?.Count(item => item.Done) ?? 0;
    [JsonIgnore] public int TotalChecklistCount => Checklist?.Count ?? 0;
    [JsonIgnore] public double ProgressRatio => TotalChecklistCount == 0 ? 0.0 : (double)CompletedChecklistCount / TotalChecklistCount;
    [JsonIgnore] public string ProgressText => $"{CompletedChecklistCount} de {TotalChecklistCount} itens concluídos";

    public static TaskNoteDocument Create(string title = "Nova nota de tarefa", string description = "", string notes = "")
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? "Nova nota de tarefa" : title.Trim();
        if (safeTitle.Length > 500) safeTitle = safeTitle[..500];
        var now = DateTimeOffset.UtcNow;
        return new TaskNoteDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Id = Guid.NewGuid(),
            Title = safeTitle,
            Status = TaskNoteStatus.Todo,
            Description = description ?? "",
            Checklist = [],
            Notes = notes ?? "",
            ExecutionLog = [],
            CreatedAt = now,
            UpdatedAt = now,
            CompletedAt = null
        };
    }

    /// <summary>
    /// Converts an existing plain text/code document into a TaskNoteDocument preserving 100% of the original content
    /// in the Notes field without splitting sentences into checklist items.
    /// </summary>
    public static TaskNoteDocument FromTextContent(string? suggestedTitle, string originalContent, string? notesRtf = null)
    {
        ArgumentNullException.ThrowIfNull(originalContent);
        var title = string.IsNullOrWhiteSpace(suggestedTitle)
            ? DeriveTitleFromText(originalContent)
            : suggestedTitle.Trim();
        if (title.Length > 500) title = title[..500];
        var doc = Create(title, description: "", notes: originalContent);
        return string.IsNullOrWhiteSpace(notesRtf) ? doc : doc with { NotesRtf = notesRtf };
    }

    private static string DeriveTitleFromText(string text)
    {
        var firstLine = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault(line => !string.IsNullOrWhiteSpace(line));
        if (string.IsNullOrWhiteSpace(firstLine)) return "Nota de tarefa";
        return firstLine.Length > 80 ? firstLine[..80] + "…" : firstLine;
    }

    public TaskNoteDocument DeepCopy() => this with
    {
        Checklist = Checklist?.Select(item => item with { }).ToArray() ?? [],
        ExecutionLog = ExecutionLog?.Select(entry => entry with { }).ToArray() ?? [],
        Images = Images?.Select(img => img with { }).ToArray() ?? []
    };

    public bool Equals(TaskNoteDocument? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return SchemaVersion == other.SchemaVersion
            && Id == other.Id
            && string.Equals(Title, other.Title, StringComparison.Ordinal)
            && Status == other.Status
            && string.Equals(Description, other.Description, StringComparison.Ordinal)
            && string.Equals(Notes, other.Notes, StringComparison.Ordinal)
            && string.Equals(NotesRtf, other.NotesRtf, StringComparison.Ordinal)
            && CreatedAt == other.CreatedAt
            && UpdatedAt == other.UpdatedAt
            && CompletedAt == other.CompletedAt
            && (Checklist ?? []).SequenceEqual(other.Checklist ?? [])
            && (ExecutionLog ?? []).SequenceEqual(other.ExecutionLog ?? [])
            && (Images ?? []).SequenceEqual(other.Images ?? []);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SchemaVersion);
        hash.Add(Id);
        hash.Add(Title, StringComparer.Ordinal);
        hash.Add(Status);
        hash.Add(Description, StringComparer.Ordinal);
        hash.Add(Notes, StringComparer.Ordinal);
        hash.Add(NotesRtf, StringComparer.Ordinal);
        hash.Add(CreatedAt);
        hash.Add(UpdatedAt);
        hash.Add(CompletedAt);
        if (Checklist != null)
            foreach (var item in Checklist) hash.Add(item);
        if (ExecutionLog != null)
            foreach (var entry in ExecutionLog) hash.Add(entry);
        if (Images != null)
            foreach (var img in Images) hash.Add(img);
        return hash.ToHashCode();
    }
}

public sealed record TaskNoteChecklistItem
{
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public string Text { get; init; } = "";
    [JsonRequired] public bool Done { get; init; }
    public string Code { get; init; } = "";
    public string Description { get; init; } = "";
    public string Color { get; init; } = "#0EA5E9";
}

public sealed record TaskNoteImageLink
{
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public string Title { get; init; } = "";
    [JsonRequired] public string FilePath { get; init; } = "";
    public Guid? FocusedStepId { get; init; }
    public int Width { get; init; } = 1200;
    public int Height { get; init; } = 800;
    public int LayerCount { get; init; }
    [JsonRequired] public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record TaskNoteExecutionEntry
{
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public DateTimeOffset CreatedAt { get; init; }
    [JsonRequired] public string Text { get; init; } = "";
}
