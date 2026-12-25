using System.Security.Claims;
using System.Text;
using AzumiFloat.Server.Auth;
using AzumiFloat.Server.Data;
using AzumiFloat.Server.Realtime;
using AzumiFloat.Server.Sync;
using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
    !args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)))
{
    builder.WebHost.UseUrls("http://0.0.0.0:5080");
}

// Database configuration (Sqlite for local dev, Postgres for server production)
var dbProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var dbConnection = builder.Configuration["Database:ConnectionString"] ?? "Data Source=data/azumi_float.db";

builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (string.Equals(dbProvider, "Postgres", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(dbProvider, "PostgreSQL", StringComparison.OrdinalIgnoreCase))
    {
        options.UseNpgsql(dbConnection);
    }
    else
    {
        options.UseSqlite(dbConnection);
    }
});

// JWT configuration
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.Secret) || jwtOptions.Secret.Length < 32)
{
    jwtOptions.Secret = "CHANGE_ME_AZUMI_FLOAT_DEV_SECRET_KEY_AT_LEAST_32_BYTES_LONG!";
}

builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<WebSocketHub>();
builder.Services.AddScoped<SyncService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var path = context.HttpContext.Request.Path;
                if (path.StartsWithSegments("/api/v1/ws"))
                {
                    var accessToken = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(accessToken))
                    {
                        context.Token = accessToken;
                    }
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// Ensure DB directory exists (for SQLite) and create schema on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (string.Equals(dbProvider, "Sqlite", StringComparison.OrdinalIgnoreCase))
    {
        var dataSourcePrefix = "Data Source=";
        var idx = dbConnection.IndexOf(dataSourcePrefix, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            var pathPart = dbConnection[(idx + dataSourcePrefix.Length)..].Split(';')[0].Trim();
            if (!string.Equals(pathPart, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(pathPart);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
        }
    }
    db.Database.EnsureCreated();
}

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    provider = dbProvider,
    timeUtc = DateTimeOffset.UtcNow
}));

static Guid GetUserId(ClaimsPrincipal user)
{
    var raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
    return Guid.Parse(raw!);
}

static async Task UpsertDeviceIfPresentAsync(
    AppDbContext db,
    Guid userId,
    string? deviceId,
    string? deviceName,
    string? platform,
    string? pushToken = null)
{
    if (string.IsNullOrWhiteSpace(deviceId)) return;
    var existing = await db.Devices.FirstOrDefaultAsync(d => d.UserId == userId && d.DeviceId == deviceId);
    if (existing is null)
    {
        db.Devices.Add(new DeviceEntity
        {
            UserId = userId,
            DeviceId = deviceId.Trim(),
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? deviceId.Trim() : deviceName.Trim(),
            Platform = string.IsNullOrWhiteSpace(platform) ? "unknown" : platform.Trim().ToLowerInvariant(),
            PushToken = pushToken,
            LastSeenAtUtc = DateTimeOffset.UtcNow
        });
    }
    else
    {
        if (!string.IsNullOrWhiteSpace(deviceName)) existing.DeviceName = deviceName.Trim();
        if (!string.IsNullOrWhiteSpace(platform)) existing.Platform = platform.Trim().ToLowerInvariant();
        if (pushToken is not null) existing.PushToken = pushToken;
        existing.LastSeenAtUtc = DateTimeOffset.UtcNow;
    }
}

// --- Auth ---
var authGroup = app.MapGroup("/api/v1/auth");

authGroup.MapPost("/register", async (
    RegisterRequest req,
    AppDbContext db,
    PasswordService passwords,
    JwtTokenService jwt) =>
{
    var username = req.Username?.Trim() ?? string.Empty;
    if (username.Length < 2 || username.Length > 64)
        return Results.BadRequest(new { error = "用户名长度需在 2-64 个字符之间" });
    if (string.IsNullOrEmpty(req.Password) || req.Password.Length < 6)
        return Results.BadRequest(new { error = "密码长度至少需要 6 个字符" });

    var exists = await db.Users.AnyAsync(u => u.Username == username);
    if (exists)
        return Results.Conflict(new { error = "用户名已存在" });

    var user = new UserEntity
    {
        Username = username,
        PasswordHash = passwords.HashPassword(req.Password)
    };
    db.Users.Add(user);
    db.UserSettings.Add(new UserSettingsEntity { UserId = user.Id });
    await UpsertDeviceIfPresentAsync(db, user.Id, req.DeviceId, req.DeviceName, req.Platform);

    var (accessToken, expiresAt) = jwt.CreateAccessToken(user.Id, user.Username);
    var refreshRaw = jwt.CreateRefreshToken();
    db.RefreshTokens.Add(new RefreshTokenEntity
    {
        UserId = user.Id,
        TokenHash = jwt.HashRefreshToken(refreshRaw),
        DeviceId = req.DeviceId,
        ExpiresAtUtc = jwt.GetRefreshTokenExpiry()
    });
    await db.SaveChangesAsync();

    return Results.Ok(new AuthResponse
    {
        AccessToken = accessToken,
        RefreshToken = refreshRaw,
        ExpiresAtUtc = expiresAt,
        User = new UserInfoDto { Id = user.Id, Username = user.Username }
    });
});

authGroup.MapPost("/login", async (
    LoginRequest req,
    AppDbContext db,
    PasswordService passwords,
    JwtTokenService jwt) =>
{
    var username = req.Username?.Trim() ?? string.Empty;
    var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);
    if (user is null || !passwords.VerifyPassword(req.Password ?? string.Empty, user.PasswordHash))
        return Results.Unauthorized();

    await UpsertDeviceIfPresentAsync(db, user.Id, req.DeviceId, req.DeviceName, req.Platform);

    var (accessToken, expiresAt) = jwt.CreateAccessToken(user.Id, user.Username);
    var refreshRaw = jwt.CreateRefreshToken();
    db.RefreshTokens.Add(new RefreshTokenEntity
    {
        UserId = user.Id,
        TokenHash = jwt.HashRefreshToken(refreshRaw),
        DeviceId = req.DeviceId,
        ExpiresAtUtc = jwt.GetRefreshTokenExpiry()
    });
    await db.SaveChangesAsync();

    return Results.Ok(new AuthResponse
    {
        AccessToken = accessToken,
        RefreshToken = refreshRaw,
        ExpiresAtUtc = expiresAt,
        User = new UserInfoDto { Id = user.Id, Username = user.Username }
    });
});

authGroup.MapPost("/refresh", async (
    RefreshRequest req,
    AppDbContext db,
    JwtTokenService jwt) =>
{
    if (string.IsNullOrWhiteSpace(req.RefreshToken))
        return Results.Unauthorized();

    var hash = jwt.HashRefreshToken(req.RefreshToken.Trim());
    var tokenEntity = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
    if (tokenEntity is null || tokenEntity.RevokedAtUtc.HasValue || tokenEntity.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        return Results.Unauthorized();

    var user = await db.Users.FirstOrDefaultAsync(u => u.Id == tokenEntity.UserId);
    if (user is null)
        return Results.Unauthorized();

    // Rotate refresh token
    tokenEntity.RevokedAtUtc = DateTimeOffset.UtcNow;
    var (accessToken, expiresAt) = jwt.CreateAccessToken(user.Id, user.Username);
    var nextRefreshRaw = jwt.CreateRefreshToken();
    db.RefreshTokens.Add(new RefreshTokenEntity
    {
        UserId = user.Id,
        TokenHash = jwt.HashRefreshToken(nextRefreshRaw),
        DeviceId = req.DeviceId ?? tokenEntity.DeviceId,
        ExpiresAtUtc = jwt.GetRefreshTokenExpiry()
    });
    await db.SaveChangesAsync();

    return Results.Ok(new AuthResponse
    {
        AccessToken = accessToken,
        RefreshToken = nextRefreshRaw,
        ExpiresAtUtc = expiresAt,
        User = new UserInfoDto { Id = user.Id, Username = user.Username }
    });
});

// --- Authenticated API ---
var api = app.MapGroup("/api/v1").RequireAuthorization();

// Tasks
api.MapGet("/tasks", async (ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var tasks = await sync.GetTasksAsync(userId, includeDeleted: false, ct);
    var sorted = tasks
        .OrderBy(t => t.IsCompleted)
        .ThenBy(t => t, TaskSorter.Instance)
        .ToList();
    return Results.Ok(sorted);
});

api.MapPost("/tasks", async (CreateTaskRequest req, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Title))
        return Results.BadRequest(new { error = "任务标题不能为空" });

    var userId = GetUserId(user);
    var priority = Math.Clamp(req.Priority, 1, 3);
    var now = DateTimeOffset.UtcNow;
    var taskDto = new TaskDto
    {
        Id = req.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
        Title = req.Title.Trim(),
        Notes = req.Notes,
        Priority = priority,
        DeadlineUtc = req.DeadlineUtc?.ToUniversalTime(),
        ReminderConfig = req.ReminderConfig ?? ReminderConfig.ForPriority((TaskPriority)priority),
        TagIds = req.TagIds ?? new List<Guid>(),
        CreatedAtUtc = req.CreatedAtUtc?.ToUniversalTime() ?? now,
        UpdatedAtUtc = now
    };

    var (saved, _) = await sync.ApplyTaskMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Task,
        EntityId = taskDto.Id,
        Op = "upsert",
        ClientUpdatedAtUtc = now,
        Task = taskDto
    }, req.DeviceId, ct);

    return Results.Created($"/api/v1/tasks/{saved.Id}", saved);
});

api.MapPatch("/tasks/{id:guid}", async (Guid id, UpdateTaskRequest req, ClaimsPrincipal user, AppDbContext db, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var existing = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
    if (existing is null)
        return Results.NotFound();

    var existingTags = await db.TaskTags.AsNoTracking()
        .Where(tt => tt.TaskId == id && tt.UserId == userId)
        .Select(tt => tt.TagId)
        .ToListAsync(ct);

    var changedFields = new List<string>();
    var dto = new TaskDto
    {
        Id = existing.Id,
        Title = existing.Title,
        Notes = existing.Notes,
        Priority = existing.Priority,
        DeadlineUtc = existing.DeadlineUtc,
        TagIds = existingTags,
        CompletedAtUtc = existing.CompletedAtUtc,
        CreatedAtUtc = existing.CreatedAtUtc,
        UpdatedAtUtc = existing.UpdatedAtUtc,
        DeletedAtUtc = existing.DeletedAtUtc,
        Version = existing.Version
    };

    if (req.Title is not null) { dto.Title = req.Title; changedFields.Add("title"); }
    if (req.Notes is not null) { dto.Notes = req.Notes; changedFields.Add("notes"); }
    if (req.Priority.HasValue) { dto.Priority = req.Priority.Value; changedFields.Add("priority"); }
    if (req.ClearDeadline) { dto.DeadlineUtc = null; changedFields.Add("deadlineUtc"); }
    else if (req.DeadlineUtc.HasValue) { dto.DeadlineUtc = req.DeadlineUtc; changedFields.Add("deadlineUtc"); }
    if (req.ReminderConfig is not null) { dto.ReminderConfig = req.ReminderConfig; changedFields.Add("reminderConfig"); }
    if (req.TagIds is not null) { dto.TagIds = req.TagIds; changedFields.Add("tagIds"); }
    if (req.ClearCompleted) { dto.CompletedAtUtc = null; changedFields.Add("completedAtUtc"); }
    else if (req.CompletedAtUtc.HasValue) { dto.CompletedAtUtc = req.CompletedAtUtc; changedFields.Add("completedAtUtc"); }

    var now = req.UpdatedAtUtc?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
    var (saved, _) = await sync.ApplyTaskMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Task,
        EntityId = id,
        Op = "upsert",
        ClientUpdatedAtUtc = now,
        ChangedFields = changedFields,
        Task = dto
    }, req.DeviceId, ct);

    return Results.Ok(saved);
});

api.MapDelete("/tasks/{id:guid}", async (Guid id, string? deviceId, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    await sync.ApplyTaskMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Task,
        EntityId = id,
        Op = "delete",
        ClientUpdatedAtUtc = DateTimeOffset.UtcNow
    }, deviceId, ct);
    return Results.NoContent();
});

// Tags
api.MapGet("/tags", async (ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    return Results.Ok(await sync.GetTagsAsync(userId, includeDeleted: false, ct));
});

api.MapPost("/tags", async (CreateTagRequest req, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Name))
        return Results.BadRequest(new { error = "标签名不能为空" });

    var userId = GetUserId(user);
    var now = DateTimeOffset.UtcNow;
    var tagDto = new TagDto
    {
        Id = req.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
        Name = req.Name.Trim(),
        Color = string.IsNullOrWhiteSpace(req.Color) ? "#727D8B" : req.Color.Trim(),
        UpdatedAtUtc = now
    };
    var (saved, _) = await sync.ApplyTagMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Tag,
        EntityId = tagDto.Id,
        Op = "upsert",
        ClientUpdatedAtUtc = now,
        Tag = tagDto
    }, req.DeviceId, ct);
    return Results.Created($"/api/v1/tags/{saved.Id}", saved);
});

api.MapPatch("/tags/{id:guid}", async (Guid id, UpdateTagRequest req, ClaimsPrincipal user, AppDbContext db, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var existing = await db.Tags.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
    if (existing is null)
        return Results.NotFound();

    var now = req.UpdatedAtUtc?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
    var dto = new TagDto
    {
        Id = id,
        Name = req.Name ?? existing.Name,
        Color = req.Color ?? existing.Color,
        UpdatedAtUtc = now,
        DeletedAtUtc = existing.DeletedAtUtc
    };
    var (saved, _) = await sync.ApplyTagMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Tag,
        EntityId = id,
        Op = "upsert",
        ClientUpdatedAtUtc = now,
        Tag = dto
    }, req.DeviceId, ct);
    return Results.Ok(saved);
});

api.MapDelete("/tags/{id:guid}", async (Guid id, string? deviceId, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    await sync.ApplyTagMutationAsync(userId, new SyncMutationDto
    {
        EntityType = SyncEntityTypes.Tag,
        EntityId = id,
        Op = "delete",
        ClientUpdatedAtUtc = DateTimeOffset.UtcNow
    }, deviceId, ct);
    return Results.NoContent();
});

// Sync
api.MapGet("/sync", async (long? sinceSeq, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var response = await sync.PullChangesAsync(userId, sinceSeq ?? 0L, ct);
    return Results.Ok(response);
});

api.MapPost("/sync", async (SyncPushRequest req, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    long latestSeq = 0;
    var tasks = new List<TaskDto>();
    var tags = new List<TagDto>();
    UserSettingsDto? settings = null;
    var appliedCount = 0;

    foreach (var mutation in req.Mutations)
    {
        switch (mutation.EntityType)
        {
            case SyncEntityTypes.Task:
            {
                var (saved, seq) = await sync.ApplyTaskMutationAsync(userId, mutation, req.DeviceId, ct);
                tasks.Add(saved);
                latestSeq = Math.Max(latestSeq, seq);
                appliedCount++;
                break;
            }
            case SyncEntityTypes.Tag:
            {
                var (saved, seq) = await sync.ApplyTagMutationAsync(userId, mutation, req.DeviceId, ct);
                tags.Add(saved);
                latestSeq = Math.Max(latestSeq, seq);
                appliedCount++;
                break;
            }
            case SyncEntityTypes.Settings when mutation.Settings is not null:
            {
                var (saved, seq) = await sync.ApplySettingsMutationAsync(userId, mutation.Settings, req.DeviceId, ct);
                settings = saved;
                latestSeq = Math.Max(latestSeq, seq);
                appliedCount++;
                break;
            }
        }
    }

    return Results.Ok(new SyncPushResponse
    {
        CursorSeq = latestSeq,
        AppliedCount = appliedCount,
        Tasks = tasks,
        Tags = tags,
        Settings = settings
    });
});

// Settings
api.MapGet("/settings", async (ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
    Results.Ok(await sync.GetOrCreateSettingsAsync(GetUserId(user), ct)));

api.MapPatch("/settings", async (UserSettingsDto req, string? deviceId, ClaimsPrincipal user, SyncService sync, CancellationToken ct) =>
{
    var (saved, _) = await sync.ApplySettingsMutationAsync(GetUserId(user), req, deviceId, ct);
    return Results.Ok(saved);
});

// Devices
api.MapPost("/devices", async (RegisterDeviceRequest req, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.DeviceId))
        return Results.BadRequest(new { error = "deviceId 不能为空" });

    var userId = GetUserId(user);
    await UpsertDeviceIfPresentAsync(db, userId, req.DeviceId, req.DeviceName, req.Platform, req.PushToken);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { status = "registered" });
});

// WebSocket real-time push
api.Map("/ws", async (HttpContext ctx, WebSocketHub hub) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    var userId = GetUserId(ctx.User);
    var deviceId = ctx.Request.Query["deviceId"].FirstOrDefault();
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    await hub.HandleConnectionAsync(userId, deviceId, socket, ctx.RequestAborted);
});

app.Run();

public partial class Program { }
