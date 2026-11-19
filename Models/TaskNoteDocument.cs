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
    [JsonRequired] public IReadOnlyList<TaskNoteExecutionEntry> ExecutionLog { get; init; } = [];
    [JsonRequired] public DateTimeOffset CreatedAt { get; init; }
    [JsonRequired] public DateTimeOffset UpdatedAt { get; init; }
    [JsonRequired] public DateTimeOffset? CompletedAt { get; init; }

    public static TaskNoteDocument Create(string title)
    {
        var now = DateTimeOffset.UtcNow;
        return new TaskNoteDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Id = Guid.NewGuid(), Title = title, Status = TaskNoteStatus.Todo,
            CreatedAt = now, UpdatedAt = now
        };
    }
}

public sealed record TaskNoteChecklistItem
{
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public string Text { get; init; } = "";
    [JsonRequired] public bool Done { get; init; }
}

public sealed record TaskNoteExecutionEntry
{
    [JsonRequired] public Guid Id { get; init; }
    [JsonRequired] public DateTimeOffset CreatedAt { get; init; }
    [JsonRequired] public string Text { get; init; } = "";
}
