using System.Text.Json.Serialization;

namespace AzumiFloat.Shared.Models;

public static class SyncEntityTypes
{
    public const string Task = "task";
    public const string Tag = "tag";
    public const string Settings = "settings";
}

public sealed class SyncMutationDto
{
    [JsonPropertyName("entityType")]
    public string EntityType { get; set; } = SyncEntityTypes.Task;

    [JsonPropertyName("entityId")]
    public Guid EntityId { get; set; }

    [JsonPropertyName("op")]
    public string Op { get; set; } = "upsert"; // "upsert" | "delete"

    [JsonPropertyName("clientUpdatedAtUtc")]
    public DateTimeOffset ClientUpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("changedFields")]
    public List<string>? ChangedFields { get; set; }

    [JsonPropertyName("task")]
    public TaskDto? Task { get; set; }

    [JsonPropertyName("tag")]
    public TagDto? Tag { get; set; }

    [JsonPropertyName("settings")]
    public UserSettingsDto? Settings { get; set; }
}

public sealed class SyncPushRequest
{
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }

    [JsonPropertyName("mutations")]
    public List<SyncMutationDto> Mutations { get; set; } = new();
}

public sealed class SyncPushResponse
{
    [JsonPropertyName("cursorSeq")]
    public long CursorSeq { get; set; }

    [JsonPropertyName("appliedCount")]
    public int AppliedCount { get; set; }

    [JsonPropertyName("tasks")]
    public List<TaskDto> Tasks { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<TagDto> Tags { get; set; } = new();

    [JsonPropertyName("settings")]
    public UserSettingsDto? Settings { get; set; }
}

public sealed class SyncChangeDto
{
    [JsonPropertyName("seq")]
    public long Seq { get; set; }

    [JsonPropertyName("entityType")]
    public string EntityType { get; set; } = string.Empty;

    [JsonPropertyName("entityId")]
    public Guid EntityId { get; set; }

    [JsonPropertyName("op")]
    public string Op { get; set; } = string.Empty;

    [JsonPropertyName("changedAtUtc")]
    public DateTimeOffset ChangedAtUtc { get; set; }

    [JsonPropertyName("originDeviceId")]
    public string? OriginDeviceId { get; set; }

    [JsonPropertyName("task")]
    public TaskDto? Task { get; set; }

    [JsonPropertyName("tag")]
    public TagDto? Tag { get; set; }

    [JsonPropertyName("settings")]
    public UserSettingsDto? Settings { get; set; }
}

public sealed class SyncPullResponse
{
    [JsonPropertyName("cursorSeq")]
    public long CursorSeq { get; set; }

    [JsonPropertyName("isFullSnapshot")]
    public bool IsFullSnapshot { get; set; }

    [JsonPropertyName("tasks")]
    public List<TaskDto> Tasks { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<TagDto> Tags { get; set; } = new();

    [JsonPropertyName("settings")]
    public UserSettingsDto? Settings { get; set; }

    [JsonPropertyName("changes")]
    public List<SyncChangeDto> Changes { get; set; } = new();
}

public sealed class WsEventDto
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "sync_available";

    [JsonPropertyName("cursorSeq")]
    public long CursorSeq { get; set; }

    [JsonPropertyName("entityType")]
    public string EntityType { get; set; } = string.Empty;

    [JsonPropertyName("entityId")]
    public Guid EntityId { get; set; }

    [JsonPropertyName("originDeviceId")]
    public string? OriginDeviceId { get; set; }
}
