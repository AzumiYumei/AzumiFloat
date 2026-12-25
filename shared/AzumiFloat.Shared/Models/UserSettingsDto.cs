using System.Text.Json.Serialization;

namespace AzumiFloat.Shared.Models;

public sealed class UserSettingsDto
{
    [JsonPropertyName("repeatOverdueReminders")]
    public bool RepeatOverdueReminders { get; set; } = true;

    [JsonPropertyName("forceExpandOnReminder")]
    public bool ForceExpandOnReminder { get; set; } = false;

    [JsonPropertyName("compactTaskCount")]
    public int CompactTaskCount { get; set; } = 3;

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;
}

public sealed class DeviceDto
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "windows";

    [JsonPropertyName("pushToken")]
    public string? PushToken { get; set; }

    [JsonPropertyName("lastSeenAtUtc")]
    public DateTimeOffset LastSeenAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RegisterDeviceRequest
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "windows";

    [JsonPropertyName("pushToken")]
    public string? PushToken { get; set; }
}
