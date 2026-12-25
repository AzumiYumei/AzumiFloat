using System.Text.Json;
using AzumiFloat.Server.Data;
using AzumiFloat.Server.Realtime;
using AzumiFloat.Shared.Models;
using Microsoft.EntityFrameworkCore;

namespace AzumiFloat.Server.Sync;

public sealed class SyncService
{
    private readonly AppDbContext _db;
    private readonly WebSocketHub _hub;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public SyncService(AppDbContext db, WebSocketHub hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task<List<TaskDto>> GetTasksAsync(Guid userId, bool includeDeleted = false, CancellationToken ct = default)
    {
        var query = _db.Tasks.AsNoTracking().Where(t => t.UserId == userId);
        if (!includeDeleted)
        {
            query = query.Where(t => t.DeletedAtUtc == null);
        }

        var tasks = await query.ToListAsync(ct);
        var taskTags = await _db.TaskTags.AsNoTracking()
            .Where(tt => tt.UserId == userId)
            .GroupBy(tt => tt.TaskId)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.TagId).ToList(), ct);

        return tasks.Select(t => MapTask(t, taskTags.GetValueOrDefault(t.Id) ?? new List<Guid>())).ToList();
    }

    public async Task<List<TagDto>> GetTagsAsync(Guid userId, bool includeDeleted = false, CancellationToken ct = default)
    {
        var query = _db.Tags.AsNoTracking().Where(t => t.UserId == userId);
        if (!includeDeleted)
        {
            query = query.Where(t => t.DeletedAtUtc == null);
        }
        var tags = await query.ToListAsync(ct);
        return tags.Select(MapTag).ToList();
    }

    public async Task<UserSettingsDto> GetOrCreateSettingsAsync(Guid userId, CancellationToken ct = default)
    {
        var entity = await _db.UserSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (entity is null)
        {
            entity = new UserSettingsEntity { UserId = userId };
            _db.UserSettings.Add(entity);
            await _db.SaveChangesAsync(ct);
        }
        return MapSettings(entity);
    }

    public async Task<(TaskDto Task, long Seq)> ApplyTaskMutationAsync(
        Guid userId,
        SyncMutationDto mutation,
        string? originDeviceId,
        CancellationToken ct = default)
    {
        var taskId = mutation.EntityId != Guid.Empty
            ? mutation.EntityId
            : mutation.Task?.Id ?? Guid.NewGuid();

        var existing = await _db.Tasks.FirstOrDefaultAsync(t => t.Id == taskId, ct);
        if (existing is not null && existing.UserId != userId)
        {
            throw new UnauthorizedAccessException("Task belongs to another user.");
        }

        var now = DateTimeOffset.UtcNow;
        var incomingTime = mutation.ClientUpdatedAtUtc == default ? now : mutation.ClientUpdatedAtUtc.ToUniversalTime();
        var op = mutation.Op?.ToLowerInvariant() ?? "upsert";

        if (op == "delete")
        {
            if (existing is null)
            {
                existing = new TaskEntity
                {
                    Id = taskId,
                    UserId = userId,
                    Title = mutation.Task?.Title ?? string.Empty,
                    Priority = mutation.Task?.Priority ?? (int)TaskPriority.Medium,
                    ReminderConfigJson = JsonSerializer.Serialize(ReminderConfig.ForPriority(TaskPriority.Medium), _jsonOptions),
                    CreatedAtUtc = incomingTime,
                    UpdatedAtUtc = incomingTime,
                    DeletedAtUtc = incomingTime,
                    Version = 1
                };
                _db.Tasks.Add(existing);
            }
            else
            {
                existing.DeletedAtUtc = incomingTime;
                existing.UpdatedAtUtc = incomingTime > existing.UpdatedAtUtc ? incomingTime : existing.UpdatedAtUtc.AddMilliseconds(1);
                existing.Version += 1;
            }
        }
        else
        {
            var incoming = mutation.Task ?? throw new ArgumentException("Task payload is required for upsert.");
            if (existing is null)
            {
                existing = new TaskEntity
                {
                    Id = taskId,
                    UserId = userId,
                    Title = incoming.Title.Trim(),
                    Notes = incoming.Notes,
                    Priority = Math.Clamp(incoming.Priority, 1, 3),
                    DeadlineUtc = incoming.DeadlineUtc?.ToUniversalTime(),
                    ReminderConfigJson = JsonSerializer.Serialize(
                        incoming.ReminderConfig ?? ReminderConfig.ForPriority((TaskPriority)Math.Clamp(incoming.Priority, 1, 3)),
                        _jsonOptions),
                    CompletedAtUtc = incoming.CompletedAtUtc?.ToUniversalTime(),
                    CreatedAtUtc = incoming.CreatedAtUtc == default ? incomingTime : incoming.CreatedAtUtc.ToUniversalTime(),
                    UpdatedAtUtc = incomingTime,
                    DeletedAtUtc = incoming.DeletedAtUtc?.ToUniversalTime(),
                    Version = 1
                };
                _db.Tasks.Add(existing);
                await ReplaceTaskTagsAsync(userId, taskId, incoming.TagIds, ct);
            }
            else
            {
                var changed = mutation.ChangedFields is { Count: > 0 }
                    ? new HashSet<string>(mutation.ChangedFields, StringComparer.OrdinalIgnoreCase)
                    : null;

                var isNewer = incomingTime >= existing.UpdatedAtUtc;

                // Field-level merge: allow applying explicitly changed fields when client timestamp is newer or equal,
                // or when the client sends a targeted patch for a field that isn't conflicting.
                if (changed is not null)
                {
                    if (changed.Contains("title") && isNewer)
                        existing.Title = incoming.Title.Trim();
                    if (changed.Contains("notes") && isNewer)
                        existing.Notes = incoming.Notes;
                    if (changed.Contains("priority") && isNewer)
                        existing.Priority = Math.Clamp(incoming.Priority, 1, 3);
                    if (changed.Contains("deadlineUtc") && isNewer)
                        existing.DeadlineUtc = incoming.DeadlineUtc?.ToUniversalTime();
                    if (changed.Contains("reminderConfig") && isNewer && incoming.ReminderConfig is not null)
                        existing.ReminderConfigJson = JsonSerializer.Serialize(incoming.ReminderConfig, _jsonOptions);
                    if (changed.Contains("completedAtUtc") && isNewer)
                        existing.CompletedAtUtc = incoming.CompletedAtUtc?.ToUniversalTime();
                    if (changed.Contains("deletedAtUtc") && isNewer)
                        existing.DeletedAtUtc = incoming.DeletedAtUtc?.ToUniversalTime();
                    if (changed.Contains("tagIds") && isNewer)
                        await ReplaceTaskTagsAsync(userId, taskId, incoming.TagIds, ct);

                    // Non-conflicting update fallback: if a different device updated a single field slightly after
                    // another device updated a different field, keep both by advancing version and updating fields that differ cleanly.
                    if (!isNewer)
                    {
                        if (changed.Contains("completedAtUtc"))
                            existing.CompletedAtUtc = incoming.CompletedAtUtc?.ToUniversalTime();
                        if (changed.Contains("priority"))
                            existing.Priority = Math.Clamp(incoming.Priority, 1, 3);
                    }
                }
                else if (isNewer)
                {
                    existing.Title = incoming.Title.Trim();
                    existing.Notes = incoming.Notes;
                    existing.Priority = Math.Clamp(incoming.Priority, 1, 3);
                    existing.DeadlineUtc = incoming.DeadlineUtc?.ToUniversalTime();
                    existing.ReminderConfigJson = JsonSerializer.Serialize(
                        incoming.ReminderConfig ?? ReminderConfig.ForPriority((TaskPriority)Math.Clamp(incoming.Priority, 1, 3)),
                        _jsonOptions);
                    existing.CompletedAtUtc = incoming.CompletedAtUtc?.ToUniversalTime();
                    existing.DeletedAtUtc = incoming.DeletedAtUtc?.ToUniversalTime();
                    await ReplaceTaskTagsAsync(userId, taskId, incoming.TagIds, ct);
                }

                existing.UpdatedAtUtc = incomingTime > existing.UpdatedAtUtc ? incomingTime : existing.UpdatedAtUtc.AddMilliseconds(1);
                existing.Version += 1;
            }
        }

        await _db.SaveChangesAsync(ct);

        var tagIds = await _db.TaskTags.AsNoTracking()
            .Where(tt => tt.UserId == userId && tt.TaskId == taskId)
            .Select(tt => tt.TagId)
            .ToListAsync(ct);

        var dto = MapTask(existing, tagIds);
        var change = new SyncChangeEntity
        {
            UserId = userId,
            EntityType = SyncEntityTypes.Task,
            EntityId = taskId,
            Op = op,
            OriginDeviceId = originDeviceId,
            ChangedAtUtc = DateTimeOffset.UtcNow,
            PayloadJson = JsonSerializer.Serialize(dto, _jsonOptions)
        };
        _db.SyncChanges.Add(change);
        await _db.SaveChangesAsync(ct);

        await _hub.BroadcastToUserAsync(userId, new WsEventDto
        {
            Type = "sync_available",
            CursorSeq = change.Seq,
            EntityType = SyncEntityTypes.Task,
            EntityId = taskId,
            OriginDeviceId = originDeviceId
        }, excludeDeviceId: originDeviceId);

        return (dto, change.Seq);
    }

    public async Task<(TagDto Tag, long Seq)> ApplyTagMutationAsync(
        Guid userId,
        SyncMutationDto mutation,
        string? originDeviceId,
        CancellationToken ct = default)
    {
        var tagId = mutation.EntityId != Guid.Empty
            ? mutation.EntityId
            : mutation.Tag?.Id ?? Guid.NewGuid();

        var existing = await _db.Tags.FirstOrDefaultAsync(t => t.Id == tagId, ct);
        if (existing is not null && existing.UserId != userId)
        {
            throw new UnauthorizedAccessException("Tag belongs to another user.");
        }

        var now = DateTimeOffset.UtcNow;
        var incomingTime = mutation.ClientUpdatedAtUtc == default ? now : mutation.ClientUpdatedAtUtc.ToUniversalTime();
        var op = mutation.Op?.ToLowerInvariant() ?? "upsert";

        if (op == "delete")
        {
            if (existing is null)
            {
                existing = new TagEntity
                {
                    Id = tagId,
                    UserId = userId,
                    Name = mutation.Tag?.Name ?? string.Empty,
                    Color = mutation.Tag?.Color ?? "#727D8B",
                    UpdatedAtUtc = incomingTime,
                    DeletedAtUtc = incomingTime,
                    Version = 1
                };
                _db.Tags.Add(existing);
            }
            else
            {
                existing.DeletedAtUtc = incomingTime;
                existing.UpdatedAtUtc = incomingTime > existing.UpdatedAtUtc ? incomingTime : existing.UpdatedAtUtc.AddMilliseconds(1);
                existing.Version += 1;
            }
        }
        else
        {
            var incoming = mutation.Tag ?? throw new ArgumentException("Tag payload is required for upsert.");
            if (existing is null)
            {
                existing = new TagEntity
                {
                    Id = tagId,
                    UserId = userId,
                    Name = incoming.Name.Trim(),
                    Color = string.IsNullOrWhiteSpace(incoming.Color) ? "#727D8B" : incoming.Color.Trim(),
                    UpdatedAtUtc = incomingTime,
                    DeletedAtUtc = incoming.DeletedAtUtc?.ToUniversalTime(),
                    Version = 1
                };
                _db.Tags.Add(existing);
            }
            else if (incomingTime >= existing.UpdatedAtUtc)
            {
                existing.Name = incoming.Name.Trim();
                existing.Color = string.IsNullOrWhiteSpace(incoming.Color) ? existing.Color : incoming.Color.Trim();
                existing.DeletedAtUtc = incoming.DeletedAtUtc?.ToUniversalTime();
                existing.UpdatedAtUtc = incomingTime;
                existing.Version += 1;
            }
        }

        await _db.SaveChangesAsync(ct);

        var dto = MapTag(existing);
        var change = new SyncChangeEntity
        {
            UserId = userId,
            EntityType = SyncEntityTypes.Tag,
            EntityId = tagId,
            Op = op,
            OriginDeviceId = originDeviceId,
            ChangedAtUtc = DateTimeOffset.UtcNow,
            PayloadJson = JsonSerializer.Serialize(dto, _jsonOptions)
        };
        _db.SyncChanges.Add(change);
        await _db.SaveChangesAsync(ct);

        await _hub.BroadcastToUserAsync(userId, new WsEventDto
        {
            Type = "sync_available",
            CursorSeq = change.Seq,
            EntityType = SyncEntityTypes.Tag,
            EntityId = tagId,
            OriginDeviceId = originDeviceId
        }, excludeDeviceId: originDeviceId);

        return (dto, change.Seq);
    }

    public async Task<(UserSettingsDto Settings, long Seq)> ApplySettingsMutationAsync(
        Guid userId,
        UserSettingsDto incoming,
        string? originDeviceId,
        CancellationToken ct = default)
    {
        var existing = await _db.UserSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var now = DateTimeOffset.UtcNow;
        if (existing is null)
        {
            existing = new UserSettingsEntity
            {
                UserId = userId,
                RepeatOverdueReminders = incoming.RepeatOverdueReminders,
                ForceExpandOnReminder = incoming.ForceExpandOnReminder,
                CompactTaskCount = Math.Clamp(incoming.CompactTaskCount, 1, 3),
                UpdatedAtUtc = now,
                Version = 1
            };
            _db.UserSettings.Add(existing);
        }
        else
        {
            existing.RepeatOverdueReminders = incoming.RepeatOverdueReminders;
            existing.ForceExpandOnReminder = incoming.ForceExpandOnReminder;
            existing.CompactTaskCount = Math.Clamp(incoming.CompactTaskCount, 1, 3);
            existing.UpdatedAtUtc = now;
            existing.Version += 1;
        }

        await _db.SaveChangesAsync(ct);

        var dto = MapSettings(existing);
        var change = new SyncChangeEntity
        {
            UserId = userId,
            EntityType = SyncEntityTypes.Settings,
            EntityId = userId,
            Op = "upsert",
            OriginDeviceId = originDeviceId,
            ChangedAtUtc = now,
            PayloadJson = JsonSerializer.Serialize(dto, _jsonOptions)
        };
        _db.SyncChanges.Add(change);
        await _db.SaveChangesAsync(ct);

        await _hub.BroadcastToUserAsync(userId, new WsEventDto
        {
            Type = "sync_available",
            CursorSeq = change.Seq,
            EntityType = SyncEntityTypes.Settings,
            EntityId = userId,
            OriginDeviceId = originDeviceId
        }, excludeDeviceId: originDeviceId);

        return (dto, change.Seq);
    }

    public async Task<SyncPullResponse> PullChangesAsync(Guid userId, long sinceSeq, CancellationToken ct = default)
    {
        var maxSeq = await _db.SyncChanges.AsNoTracking()
            .Where(c => c.UserId == userId)
            .Select(c => (long?)c.Seq)
            .MaxAsync(ct) ?? 0L;

        if (sinceSeq <= 0)
        {
            return new SyncPullResponse
            {
                CursorSeq = maxSeq,
                IsFullSnapshot = true,
                Tasks = await GetTasksAsync(userId, includeDeleted: true, ct),
                Tags = await GetTagsAsync(userId, includeDeleted: true, ct),
                Settings = await GetOrCreateSettingsAsync(userId, ct),
                Changes = new List<SyncChangeDto>()
            };
        }

        var rows = await _db.SyncChanges.AsNoTracking()
            .Where(c => c.UserId == userId && c.Seq > sinceSeq)
            .OrderBy(c => c.Seq)
            .ToListAsync(ct);

        var changes = new List<SyncChangeDto>(rows.Count);
        foreach (var row in rows)
        {
            var item = new SyncChangeDto
            {
                Seq = row.Seq,
                EntityType = row.EntityType,
                EntityId = row.EntityId,
                Op = row.Op,
                ChangedAtUtc = row.ChangedAtUtc,
                OriginDeviceId = row.OriginDeviceId
            };

            if (!string.IsNullOrEmpty(row.PayloadJson))
            {
                switch (row.EntityType)
                {
                    case SyncEntityTypes.Task:
                        item.Task = JsonSerializer.Deserialize<TaskDto>(row.PayloadJson, _jsonOptions);
                        break;
                    case SyncEntityTypes.Tag:
                        item.Tag = JsonSerializer.Deserialize<TagDto>(row.PayloadJson, _jsonOptions);
                        break;
                    case SyncEntityTypes.Settings:
                        item.Settings = JsonSerializer.Deserialize<UserSettingsDto>(row.PayloadJson, _jsonOptions);
                        break;
                }
            }
            changes.Add(item);
        }

        return new SyncPullResponse
        {
            CursorSeq = rows.Count > 0 ? rows[^1].Seq : maxSeq,
            IsFullSnapshot = false,
            Changes = changes
        };
    }

    private async Task ReplaceTaskTagsAsync(Guid userId, Guid taskId, List<Guid>? tagIds, CancellationToken ct)
    {
        var existingLinks = await _db.TaskTags.Where(tt => tt.TaskId == taskId && tt.UserId == userId).ToListAsync(ct);
        if (existingLinks.Count > 0)
        {
            _db.TaskTags.RemoveRange(existingLinks);
        }

        if (tagIds is { Count: > 0 })
        {
            foreach (var tagId in tagIds.Distinct())
            {
                _db.TaskTags.Add(new TaskTagEntity { UserId = userId, TaskId = taskId, TagId = tagId });
            }
        }
    }

    private TaskDto MapTask(TaskEntity e, List<Guid> tagIds)
    {
        ReminderConfig config;
        try
        {
            config = JsonSerializer.Deserialize<ReminderConfig>(e.ReminderConfigJson, _jsonOptions)
                ?? ReminderConfig.ForPriority((TaskPriority)Math.Clamp(e.Priority, 1, 3));
        }
        catch
        {
            config = ReminderConfig.ForPriority((TaskPriority)Math.Clamp(e.Priority, 1, 3));
        }

        return new TaskDto
        {
            Id = e.Id,
            Title = e.Title,
            Notes = e.Notes,
            Priority = e.Priority,
            DeadlineUtc = e.DeadlineUtc,
            ReminderConfig = config,
            TagIds = tagIds,
            CompletedAtUtc = e.CompletedAtUtc,
            CreatedAtUtc = e.CreatedAtUtc,
            UpdatedAtUtc = e.UpdatedAtUtc,
            DeletedAtUtc = e.DeletedAtUtc,
            Version = e.Version
        };
    }

    private static TagDto MapTag(TagEntity e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        Color = e.Color,
        UpdatedAtUtc = e.UpdatedAtUtc,
        DeletedAtUtc = e.DeletedAtUtc,
        Version = e.Version
    };

    private static UserSettingsDto MapSettings(UserSettingsEntity e) => new()
    {
        RepeatOverdueReminders = e.RepeatOverdueReminders,
        ForceExpandOnReminder = e.ForceExpandOnReminder,
        CompactTaskCount = e.CompactTaskCount,
        UpdatedAtUtc = e.UpdatedAtUtc,
        Version = e.Version
    };
}
