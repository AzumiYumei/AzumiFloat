using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AzumiFloat.Shared.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AzumiFloat.Tests;

public sealed class TestServerFactory : WebApplicationFactory<Program>, IDisposable
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"azumi_test_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:ConnectionString", $"Data Source={DbPath}");
        builder.UseSetting("Jwt:Secret", "TEST_ONLY_SECRET_KEY_THAT_IS_DEFINITELY_OVER_32_BYTES_LONG!");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:ConnectionString"] = $"Data Source={DbPath}",
                ["Jwt:Secret"] = "TEST_ONLY_SECRET_KEY_THAT_IS_DEFINITELY_OVER_32_BYTES_LONG!"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(DbPath)) File.Delete(DbPath);
        }
        catch { }
    }
}

public sealed class BackendIntegrationTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Auth_Crud_SyncDelta_And_WebSocketPush_WorkEndToEnd()
    {
        using var factory = new TestServerFactory();
        using var client = factory.CreateClient();

        // 1. Health
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        // 2. Register
        var regResp = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Username = "azumi_user",
            Password = "password123",
            DeviceId = "win-dev-1",
            DeviceName = "PC",
            Platform = "windows"
        }, _json);
        Assert.Equal(HttpStatusCode.OK, regResp.StatusCode);
        var auth = await regResp.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrEmpty(auth!.AccessToken));

        // 3. Refresh token rotation
        var refResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest
        {
            RefreshToken = auth.RefreshToken,
            DeviceId = "win-dev-1"
        }, _json);
        Assert.Equal(HttpStatusCode.OK, refResp.StatusCode);
        var rotated = await refResp.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.NotNull(rotated);
        Assert.NotEqual(auth.RefreshToken, rotated!.RefreshToken);

        // Old refresh token must be rejected
        var oldRefResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest
        {
            RefreshToken = auth.RefreshToken
        }, _json);
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefResp.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.AccessToken);

        // 4. Connect Android device WebSocket listener
        var wsClient = factory.Server.CreateWebSocketClient();
        var wsUri = new Uri($"ws://localhost/api/v1/ws?access_token={Uri.EscapeDataString(rotated.AccessToken)}&deviceId=android-dev-1");
        using var ws = await wsClient.ConnectAsync(wsUri, CancellationToken.None);

        // 5. Create Tag & Task from Windows device
        var tagResp = await client.PostAsJsonAsync("/api/v1/tags", new CreateTagRequest
        {
            Name = "工作",
            Color = "#D47A79",
            DeviceId = "win-dev-1"
        }, _json);
        Assert.Equal(HttpStatusCode.Created, tagResp.StatusCode);
        var tag = await tagResp.Content.ReadFromJsonAsync<TagDto>(_json);
        Assert.NotNull(tag);

        var taskResp = await client.PostAsJsonAsync("/api/v1/tasks", new CreateTaskRequest
        {
            Title = "完成渲染管线性能测试",
            Priority = (int)TaskPriority.High,
            DeadlineUtc = DateTimeOffset.UtcNow.AddHours(3),
            TagIds = new List<Guid> { tag!.Id },
            DeviceId = "win-dev-1"
        }, _json);
        Assert.Equal(HttpStatusCode.Created, taskResp.StatusCode);
        var createdTask = await taskResp.Content.ReadFromJsonAsync<TaskDto>(_json);
        Assert.NotNull(createdTask);

        // 6. Verify WebSocket push arrived on Android device
        var buffer = new byte[4096];
        using var recvCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var msg = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), recvCts.Token);
        var text = Encoding.UTF8.GetString(buffer, 0, msg.Count);
        Assert.Contains("sync_available", text);

        // 7. Full snapshot pull
        var snap = await client.GetFromJsonAsync<SyncPullResponse>("/api/v1/sync?sinceSeq=0", _json);
        Assert.NotNull(snap);
        Assert.True(snap!.IsFullSnapshot);
        Assert.Single(snap.Tasks);
        Assert.Single(snap.Tags);
        var seqAfterCreate = snap.CursorSeq;

        // 8. Patch & soft-delete propagation via delta pull
        var patchResp = await client.PatchAsJsonAsync($"/api/v1/tasks/{createdTask!.Id}", new UpdateTaskRequest
        {
            Priority = (int)TaskPriority.Low,
            DeviceId = "android-dev-1"
        }, _json);
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);

        var delResp = await client.DeleteAsync($"/api/v1/tasks/{createdTask.Id}?deviceId=android-dev-1");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);

        var delta = await client.GetFromJsonAsync<SyncPullResponse>($"/api/v1/sync?sinceSeq={seqAfterCreate}", _json);
        Assert.NotNull(delta);
        Assert.False(delta!.IsFullSnapshot);
        Assert.True(delta.Changes.Count >= 2);
        Assert.Contains(delta.Changes, c => c.Op == "delete" && c.EntityId == createdTask.Id);

        // Active task list must now be empty
        var activeTasks = await client.GetFromJsonAsync<List<TaskDto>>("/api/v1/tasks", _json);
        Assert.NotNull(activeTasks);
        Assert.Empty(activeTasks!);

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }
}
