using System.Text.Json.Serialization;

namespace AzumiFloat.Shared.Models;

public sealed class TagDto
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("color")]
    public string Color { get; set; } = "#727D8B";

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("deletedAtUtc")]
    public DateTimeOffset? DeletedAtUtc { get; set; }

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;
}

public sealed class CreateTagRequest
{
    [JsonPropertyName("id")]
    public Guid? Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("color")]
    public string Color { get; set; } = "#727D8B";

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }
}

public sealed class UpdateTagRequest
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("color")]
    public string? Color { get; set; }

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }
}
