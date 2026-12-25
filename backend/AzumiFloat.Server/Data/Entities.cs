using System.ComponentModel.DataAnnotations;

namespace AzumiFloat.Server.Data;

public sealed class UserEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [MaxLength(64)]
    public string Username { get; set; } = string.Empty;

    [MaxLength(256)]
    public string PasswordHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RefreshTokenEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    [MaxLength(128)]
    public string TokenHash { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? DeviceId { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class DeviceEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    [MaxLength(128)]
    public string DeviceId { get; set; } = string.Empty;

    [MaxLength(128)]
    public string DeviceName { get; set; } = string.Empty;

    [MaxLength(32)]
    public string Platform { get; set; } = "windows";

    [MaxLength(512)]
    public string? PushToken { get; set; }

    public DateTimeOffset LastSeenAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class TaskEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    [MaxLength(512)]
    public string Title { get; set; } = string.Empty;

    public string? Notes { get; set; }
    public int Priority { get; set; } = 2;
    public DateTimeOffset? DeadlineUtc { get; set; }
    public string ReminderConfigJson { get; set; } = "{}";
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class TagEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(16)]
    public string Color { get; set; } = "#727D8B";

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class TaskTagEntity
{
    public Guid UserId { get; set; }
    public Guid TaskId { get; set; }
    public Guid TagId { get; set; }
}

public sealed class UserSettingsEntity
{
    public Guid UserId { get; set; }
    public bool RepeatOverdueReminders { get; set; } = true;
    public bool ForceExpandOnReminder { get; set; } = false;
    public int CompactTaskCount { get; set; } = 3;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class SyncChangeEntity
{
    public long Seq { get; set; }
    public Guid UserId { get; set; }

    [MaxLength(32)]
    public string EntityType { get; set; } = string.Empty;

    public Guid EntityId { get; set; }

    [MaxLength(16)]
    public string Op { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? OriginDeviceId { get; set; }

    public DateTimeOffset ChangedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? PayloadJson { get; set; }
}
