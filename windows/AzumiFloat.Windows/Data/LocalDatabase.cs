using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using Microsoft.Data.Sqlite;

namespace AzumiFloat.Windows.Data;

public enum FloatMode
{
    Expanded = 0,
    Compact = 1,
    Docked = 2
}

public sealed class LocalAppSettings
{
    public bool TopMost { get; set; } = true;
    public double Opacity { get; set; } = 0.96;
    public bool AutoHideOnBlur { get; set; } = false;
    public bool AutoHideOnFullscreen { get; set; } = true;
    public bool RepeatOverdueReminders { get; set; } = true;
    public bool ForceExpandOnReminder { get; set; } = false;
    public int CompactTaskCount { get; set; } = 3;
    public string ServerUrl { get; set; } = "http://localhost:5080";
    public string DeviceId { get; set; } = $"win-{Environment.MachineName}-{Guid.NewGuid():N}".Substring(0, Math.Min(32, $"win-{Environment.MachineName}-{Guid.NewGuid():N}".Length));
    public string? Username { get; set; }
    public double? ExpandedLeft { get; set; } = null;
    public double ExpandedTop { get; set; } = 90;
    public double ExpandedWidth { get; set; } = 360;
    public double ExpandedHeight { get; set; } = 560;
    public FloatMode LastMode { get; set; } = FloatMode.Expanded;
    public string DockSide { get; set; } = "Right"; // "Left" | "Right"
}

public sealed class PendingSyncOp
{
    public long Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Op { get; set; } = "upsert";
    public string? ChangedFieldsJson { get; set; }
    public string? PayloadJson { get; set; }
    public DateTimeOffset ClientUpdatedAtUtc { get; set; }
}

public sealed class LocalDatabase : IDisposable
{
    private readonly string _connectionString;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly object _lock = new();

    public LocalDatabase(string? customPath = null)
    {
        var dbPath = customPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AzumiFloat",
            "azumi_float.db");

        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = $"Data Source={dbPath};Cache=Shared";
        Initialize();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void Initialize()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;

                CREATE TABLE IF NOT EXISTS tasks (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    notes TEXT,
                    priority INTEGER NOT NULL,
                    deadline_ticks INTEGER,
                    reminder_json TEXT NOT NULL,
                    completed_ticks INTEGER,
                    created_ticks INTEGER NOT NULL,
                    updated_ticks INTEGER NOT NULL,
                    deleted_ticks INTEGER,
                    version INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS tags (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL,
                    updated_ticks INTEGER NOT NULL,
                    deleted_ticks INTEGER,
                    version INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS task_tags (
                    task_id TEXT NOT NULL,
                    tag_id TEXT NOT NULL,
                    PRIMARY KEY (task_id, tag_id)
                );

                CREATE TABLE IF NOT EXISTS pending_sync_ops (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    entity_type TEXT NOT NULL,
                    entity_id TEXT NOT NULL,
                    op TEXT NOT NULL,
                    changed_fields_json TEXT,
                    payload_json TEXT,
                    client_updated_ticks INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS meta (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public List<TaskDto> GetTasks(bool includeDeleted = false)
    {
        lock (_lock)
        {
            using var conn = Open();
            var tagMap = new Dictionary<Guid, List<Guid>>();
            using (var tagCmd = conn.CreateCommand())
            {
                tagCmd.CommandText = "SELECT task_id, tag_id FROM task_tags";
                using var reader = tagCmd.ExecuteReader();
                while (reader.Read())
                {
                    if (Guid.TryParse(reader.GetString(0), out var taskId) &&
                        Guid.TryParse(reader.GetString(1), out var tagId))
                    {
                        if (!tagMap.TryGetValue(taskId, out var list))
                        {
                            list = new List<Guid>();
                            tagMap[taskId] = list;
                        }
                        list.Add(tagId);
                    }
                }
            }

            var tasks = new List<TaskDto>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = includeDeleted
                    ? "SELECT id, title, notes, priority, deadline_ticks, reminder_json, completed_ticks, created_ticks, updated_ticks, deleted_ticks, version FROM tasks"
                    : "SELECT id, title, notes, priority, deadline_ticks, reminder_json, completed_ticks, created_ticks, updated_ticks, deleted_ticks, version FROM tasks WHERE deleted_ticks IS NULL";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var id = Guid.Parse(reader.GetString(0));
                    var priority = reader.GetInt32(3);
                    ReminderConfig reminder;
                    try
                    {
                        reminder = JsonSerializer.Deserialize<ReminderConfig>(reader.GetString(5), _json)
                            ?? ReminderConfig.ForPriority((TaskPriority)Math.Clamp(priority, 1, 3));
                    }
                    catch
                    {
                        reminder = ReminderConfig.ForPriority((TaskPriority)Math.Clamp(priority, 1, 3));
                    }

                    tasks.Add(new TaskDto
                    {
                        Id = id,
                        Title = reader.GetString(1),
                        Notes = reader.IsDBNull(2) ? null : reader.GetString(2),
                        Priority = priority,
                        DeadlineUtc = reader.IsDBNull(4) ? null : new DateTimeOffset(reader.GetInt64(4), TimeSpan.Zero),
                        ReminderConfig = reminder,
                        TagIds = tagMap.GetValueOrDefault(id) ?? new List<Guid>(),
                        CompletedAtUtc = reader.IsDBNull(6) ? null : new DateTimeOffset(reader.GetInt64(6), TimeSpan.Zero),
                        CreatedAtUtc = new DateTimeOffset(reader.GetInt64(7), TimeSpan.Zero),
                        UpdatedAtUtc = new DateTimeOffset(reader.GetInt64(8), TimeSpan.Zero),
                        DeletedAtUtc = reader.IsDBNull(9) ? null : new DateTimeOffset(reader.GetInt64(9), TimeSpan.Zero),
                        Version = reader.GetInt32(10)
                    });
                }
            }

            return tasks;
        }
    }

    public List<TaskDto> GetSortedIncompleteTasks() => TaskSorter.SortIncomplete(GetTasks());

    public void UpsertTask(TaskDto task)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO tasks (id, title, notes, priority, deadline_ticks, reminder_json, completed_ticks, created_ticks, updated_ticks, deleted_ticks, version)
                    VALUES ($id, $title, $notes, $priority, $deadline, $reminder, $completed, $created, $updated, $deleted, $version)
                    ON CONFLICT(id) DO UPDATE SET
                        title = excluded.title,
                        notes = excluded.notes,
                        priority = excluded.priority,
                        deadline_ticks = excluded.deadline_ticks,
                        reminder_json = excluded.reminder_json,
                        completed_ticks = excluded.completed_ticks,
                        updated_ticks = excluded.updated_ticks,
                        deleted_ticks = excluded.deleted_ticks,
                        version = excluded.version
                    """;
                cmd.Parameters.AddWithValue("$id", task.Id.ToString());
                cmd.Parameters.AddWithValue("$title", task.Title);
                cmd.Parameters.AddWithValue("$notes", (object?)task.Notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$priority", Math.Clamp(task.Priority, 1, 3));
                cmd.Parameters.AddWithValue("$deadline", task.DeadlineUtc.HasValue ? task.DeadlineUtc.Value.ToUniversalTime().Ticks : DBNull.Value);
                cmd.Parameters.AddWithValue("$reminder", JsonSerializer.Serialize(task.ReminderConfig ?? ReminderConfig.ForPriority(task.PriorityEnum), _json));
                cmd.Parameters.AddWithValue("$completed", task.CompletedAtUtc.HasValue ? task.CompletedAtUtc.Value.ToUniversalTime().Ticks : DBNull.Value);
                cmd.Parameters.AddWithValue("$created", task.CreatedAtUtc.ToUniversalTime().Ticks);
                cmd.Parameters.AddWithValue("$updated", task.UpdatedAtUtc.ToUniversalTime().Ticks);
                cmd.Parameters.AddWithValue("$deleted", task.DeletedAtUtc.HasValue ? task.DeletedAtUtc.Value.ToUniversalTime().Ticks : DBNull.Value);
                cmd.Parameters.AddWithValue("$version", task.Version);
                cmd.ExecuteNonQuery();
            }

            using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM task_tags WHERE task_id = $taskId";
                del.Parameters.AddWithValue("$taskId", task.Id.ToString());
                del.ExecuteNonQuery();
            }

            foreach (var tagId in task.TagIds.Distinct())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT OR IGNORE INTO task_tags (task_id, tag_id) VALUES ($taskId, $tagId)";
                ins.Parameters.AddWithValue("$taskId", task.Id.ToString());
                ins.Parameters.AddWithValue("$tagId", tagId.ToString());
                ins.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public List<TagDto> GetTags(bool includeDeleted = false)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = includeDeleted
                ? "SELECT id, name, color, updated_ticks, deleted_ticks, version FROM tags ORDER BY name ASC"
                : "SELECT id, name, color, updated_ticks, deleted_ticks, version FROM tags WHERE deleted_ticks IS NULL ORDER BY name ASC";
            var list = new List<TagDto>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new TagDto
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    Name = reader.GetString(1),
                    Color = reader.GetString(2),
                    UpdatedAtUtc = new DateTimeOffset(reader.GetInt64(3), TimeSpan.Zero),
                    DeletedAtUtc = reader.IsDBNull(4) ? null : new DateTimeOffset(reader.GetInt64(4), TimeSpan.Zero),
                    Version = reader.GetInt32(5)
                });
            }
            return list;
        }
    }

    public void UpsertTag(TagDto tag)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO tags (id, name, color, updated_ticks, deleted_ticks, version)
                VALUES ($id, $name, $color, $updated, $deleted, $version)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    color = excluded.color,
                    updated_ticks = excluded.updated_ticks,
                    deleted_ticks = excluded.deleted_ticks,
                    version = excluded.version
                """;
            cmd.Parameters.AddWithValue("$id", tag.Id.ToString());
            cmd.Parameters.AddWithValue("$name", tag.Name);
            cmd.Parameters.AddWithValue("$color", tag.Color);
            cmd.Parameters.AddWithValue("$updated", tag.UpdatedAtUtc.ToUniversalTime().Ticks);
            cmd.Parameters.AddWithValue("$deleted", tag.DeletedAtUtc.HasValue ? tag.DeletedAtUtc.Value.ToUniversalTime().Ticks : DBNull.Value);
            cmd.Parameters.AddWithValue("$version", tag.Version);
            cmd.ExecuteNonQuery();
        }
    }

    public void EnqueueSyncOp(SyncMutationDto mutation)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            string? payload = mutation.EntityType switch
            {
                SyncEntityTypes.Task => mutation.Task is null ? null : JsonSerializer.Serialize(mutation.Task, _json),
                SyncEntityTypes.Tag => mutation.Tag is null ? null : JsonSerializer.Serialize(mutation.Tag, _json),
                SyncEntityTypes.Settings => mutation.Settings is null ? null : JsonSerializer.Serialize(mutation.Settings, _json),
                _ => null
            };

            cmd.CommandText = """
                INSERT INTO pending_sync_ops (entity_type, entity_id, op, changed_fields_json, payload_json, client_updated_ticks)
                VALUES ($type, $id, $op, $fields, $payload, $ticks)
                """;
            cmd.Parameters.AddWithValue("$type", mutation.EntityType);
            cmd.Parameters.AddWithValue("$id", mutation.EntityId.ToString());
            cmd.Parameters.AddWithValue("$op", mutation.Op);
            cmd.Parameters.AddWithValue("$fields", mutation.ChangedFields is null ? DBNull.Value : JsonSerializer.Serialize(mutation.ChangedFields, _json));
            cmd.Parameters.AddWithValue("$payload", (object?)payload ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ticks", mutation.ClientUpdatedAtUtc.ToUniversalTime().Ticks);
            cmd.ExecuteNonQuery();
        }
    }

    public List<PendingSyncOp> GetPendingSyncOps()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, entity_type, entity_id, op, changed_fields_json, payload_json, client_updated_ticks FROM pending_sync_ops ORDER BY id ASC";
            var list = new List<PendingSyncOp>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new PendingSyncOp
                {
                    Id = reader.GetInt64(0),
                    EntityType = reader.GetString(1),
                    EntityId = Guid.Parse(reader.GetString(2)),
                    Op = reader.GetString(3),
                    ChangedFieldsJson = reader.IsDBNull(4) ? null : reader.GetString(4),
                    PayloadJson = reader.IsDBNull(5) ? null : reader.GetString(5),
                    ClientUpdatedAtUtc = new DateTimeOffset(reader.GetInt64(6), TimeSpan.Zero)
                });
            }
            return list;
        }
    }

    public void RemovePendingSyncOpsUpTo(long maxId)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM pending_sync_ops WHERE id <= $maxId";
            cmd.Parameters.AddWithValue("$maxId", maxId);
            cmd.ExecuteNonQuery();
        }
    }

    public int GetPendingSyncOpCount()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM pending_sync_ops";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    public string? GetMeta(string key)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMeta(string key, string value)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO meta (key, value) VALUES ($key, $val)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value
                """;
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$val", value);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteMeta(string key)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM meta WHERE key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetProtectedSecret(string key, string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            DeleteMeta(key);
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plainText);
            var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            SetMeta(key, Convert.ToBase64String(protectedBytes));
        }
        catch
        {
            SetMeta(key, plainText);
        }
    }

    public string? GetProtectedSecret(string key)
    {
        var raw = GetMeta(key);
        if (string.IsNullOrEmpty(raw)) return null;
        try
        {
            var bytes = Convert.FromBase64String(raw);
            var plain = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return raw;
        }
    }

    public LocalAppSettings LoadSettings()
    {
        var raw = GetMeta("app_settings");
        if (string.IsNullOrEmpty(raw))
        {
            var defaults = new LocalAppSettings();
            SaveSettings(defaults);
            return defaults;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<LocalAppSettings>(raw, _json) ?? new LocalAppSettings();
            if (string.IsNullOrWhiteSpace(settings.DeviceId))
            {
                settings.DeviceId = $"win-{Guid.NewGuid():N}".Substring(0, 20);
                SaveSettings(settings);
            }
            return settings;
        }
        catch
        {
            return new LocalAppSettings();
        }
    }

    public void SaveSettings(LocalAppSettings settings)
    {
        if (settings.ExpandedLeft.HasValue && !double.IsFinite(settings.ExpandedLeft.Value))
            settings.ExpandedLeft = null;
        if (!double.IsFinite(settings.ExpandedTop))
            settings.ExpandedTop = 90;
        if (!double.IsFinite(settings.ExpandedWidth))
            settings.ExpandedWidth = 360;
        if (!double.IsFinite(settings.ExpandedHeight))
            settings.ExpandedHeight = 560;
        if (!double.IsFinite(settings.Opacity))
            settings.Opacity = 0.96;

        SetMeta("app_settings", JsonSerializer.Serialize(settings, _json));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
    }
}
