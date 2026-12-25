using System.Text.Json.Serialization;

namespace AzumiFloat.Shared.Models;

public sealed class TaskDto
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("priority")]
    public int Priority { get; set; } = (int)TaskPriority.Medium;

    [JsonPropertyName("deadlineUtc")]
    public DateTimeOffset? DeadlineUtc { get; set; }

    [JsonPropertyName("reminderConfig")]
    public ReminderConfig ReminderConfig { get; set; } = ReminderConfig.ForPriority(TaskPriority.Medium);

    [JsonPropertyName("tagIds")]
    public List<Guid> TagIds { get; set; } = new();

    [JsonPropertyName("completedAtUtc")]
    public DateTimeOffset? CompletedAtUtc { get; set; }

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("deletedAtUtc")]
    public DateTimeOffset? DeletedAtUtc { get; set; }

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonIgnore]
    public TaskPriority PriorityEnum => Enum.IsDefined(typeof(TaskPriority), Priority)
        ? (TaskPriority)Priority
        : TaskPriority.Medium;

    [JsonIgnore]
    public bool IsCompleted => CompletedAtUtc.HasValue;

    [JsonIgnore]
    public bool IsDeleted => DeletedAtUtc.HasValue;
}

public sealed class CreateTaskRequest
{
    [JsonPropertyName("id")]
    public Guid? Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("priority")]
    public int Priority { get; set; } = (int)TaskPriority.Medium;

    [JsonPropertyName("deadlineUtc")]
    public DateTimeOffset? DeadlineUtc { get; set; }

    [JsonPropertyName("reminderConfig")]
    public ReminderConfig? ReminderConfig { get; set; }

    [JsonPropertyName("tagIds")]
    public List<Guid>? TagIds { get; set; }

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset? CreatedAtUtc { get; set; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }
}

public sealed class UpdateTaskRequest
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("priority")]
    public int? Priority { get; set; }

    [JsonPropertyName("deadlineUtc")]
    public DateTimeOffset? DeadlineUtc { get; set; }

    [JsonPropertyName("clearDeadline")]
    public bool ClearDeadline { get; set; }

    [JsonPropertyName("reminderConfig")]
    public ReminderConfig? ReminderConfig { get; set; }

    [JsonPropertyName("tagIds")]
    public List<Guid>? TagIds { get; set; }

    [JsonPropertyName("completedAtUtc")]
    public DateTimeOffset? CompletedAtUtc { get; set; }

    [JsonPropertyName("clearCompleted")]
    public bool ClearCompleted { get; set; }

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }
}
