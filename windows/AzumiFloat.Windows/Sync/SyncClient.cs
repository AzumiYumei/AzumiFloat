using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AzumiFloat.Shared.Models;
using AzumiFloat.Windows.Data;

namespace AzumiFloat.Windows.Sync;

public enum SyncConnectionState
{
    Offline = 0,
    Connecting = 1,
    Online = 2,
    Syncing = 3,
    Unauthenticated = 4
}

public sealed class SyncClient : IDisposable
{
    private const string AccessTokenKey = "auth_access_token";
    private const string RefreshTokenKey = "auth_refresh_token";
    private const string CursorSeqKey = "sync_cursor_seq";

    private readonly LocalDatabase _db;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private CancellationTokenSource? _wsCts;
    private Task? _wsLoopTask;
    private CancellationTokenSource? _debounceCts;

    private string? _accessToken;
    private string? _refreshToken;
    private long _cursorSeq;

    public SyncConnectionState State { get; private set; } = SyncConnectionState.Unauthenticated;
    public string StatusText { get; private set; } = "未登录同步";
    public bool IsLoggedIn => !string.IsNullOrEmpty(_refreshToken);

    public event Action? StateChanged;
    public event Action? DataMergedFromRemote;

    public SyncClient(LocalDatabase db)
    {
        _db = db;
        _accessToken = _db.GetProtectedSecret(AccessTokenKey);
        _refreshToken = _db.GetProtectedSecret(RefreshTokenKey);
        if (long.TryParse(_db.GetMeta(CursorSeqKey), out var seq))
        {
            _cursorSeq = seq;
        }
        UpdateState(IsLoggedIn ? SyncConnectionState.Offline : SyncConnectionState.Unauthenticated,
            IsLoggedIn ? "等待连接同步..." : "本地模式（未登录）");
    }

    public void Start()
    {
        if (!IsLoggedIn) return;
        StopWebSocket();
        _wsCts = new CancellationTokenSource();
        _wsLoopTask = Task.Run(() => WebSocketLoopAsync(_wsCts.Token));
        _ = Task.Run(() => SyncNowAsync());
    }

    public void StopWebSocket()
    {
        try
        {
            _wsCts?.Cancel();
            _wsCts?.Dispose();
        }
        catch { }
        _wsCts = null;
    }

    public async Task<(bool Ok, string Message)> LoginAsync(string serverUrl, string username, string password) =>
        await AuthenticateAsync(serverUrl, "/api/v1/auth/login", username, password);

    public async Task<(bool Ok, string Message)> RegisterAsync(string serverUrl, string username, string password) =>
        await AuthenticateAsync(serverUrl, "/api/v1/auth/register", username, password);

    private async Task<(bool Ok, string Message)> AuthenticateAsync(string serverUrl, string path, string username, string password)
    {
        try
        {
            var baseUrl = NormalizeUrl(serverUrl);
            var settings = _db.LoadSettings();
            settings.ServerUrl = baseUrl;
            _db.SaveSettings(settings);

            var payload = new LoginRequest
            {
                Username = username.Trim(),
                Password = password,
                DeviceId = settings.DeviceId,
                DeviceName = Environment.MachineName,
                Platform = "windows"
            };

            var resp = await _http.PostAsJsonAsync(baseUrl + path, payload, _json);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                return (false, $"失败 ({(int)resp.StatusCode}): {body}");
            }

            var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(_json);
            if (auth is null || string.IsNullOrEmpty(auth.AccessToken))
            {
                return (false, "服务端返回无效响应");
            }

            SaveTokens(auth.AccessToken, auth.RefreshToken);
            settings.Username = auth.User.Username;
            _db.SaveSettings(settings);

            // Reset cursor to pull full snapshot on new login
            _cursorSeq = 0;
            _db.SetMeta(CursorSeqKey, "0");

            Start();
            return (true, $"已登录：{auth.User.Username}");
        }
        catch (Exception ex)
        {
            return (false, $"连接失败: {ex.Message}");
        }
    }

    public void Logout()
    {
        StopWebSocket();
        _accessToken = null;
        _refreshToken = null;
        _cursorSeq = 0;
        _db.DeleteMeta(AccessTokenKey);
        _db.DeleteMeta(RefreshTokenKey);
        _db.SetMeta(CursorSeqKey, "0");

        var settings = _db.LoadSettings();
        settings.Username = null;
        _db.SaveSettings(settings);

        UpdateState(SyncConnectionState.Unauthenticated, "本地模式（未登录）");
    }

    public void SchedulePush(bool debounced = false)
    {
        if (!IsLoggedIn) return;
        if (!debounced)
        {
            _ = Task.Run(() => SyncNowAsync());
            return;
        }

        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                await SyncNowAsync();
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    public async Task SyncNowAsync()
    {
        if (!IsLoggedIn) return;
        if (!await _syncLock.WaitAsync(0)) return;

        try
        {
            UpdateState(SyncConnectionState.Syncing, "正在同步...");
            var settings = _db.LoadSettings();
            var baseUrl = NormalizeUrl(settings.ServerUrl);

            // 1. Push pending local mutations
            var pending = _db.GetPendingSyncOps();
            if (pending.Count > 0)
            {
                var mutations = new List<SyncMutationDto>(pending.Count);
                foreach (var op in pending)
                {
                    var m = new SyncMutationDto
                    {
                        EntityType = op.EntityType,
                        EntityId = op.EntityId,
                        Op = op.Op,
                        ClientUpdatedAtUtc = op.ClientUpdatedAtUtc,
                        ChangedFields = string.IsNullOrEmpty(op.ChangedFieldsJson)
                            ? null
                            : JsonSerializer.Deserialize<List<string>>(op.ChangedFieldsJson, _json)
                    };

                    if (!string.IsNullOrEmpty(op.PayloadJson))
                    {
                        switch (op.EntityType)
                        {
                            case SyncEntityTypes.Task:
                                m.Task = JsonSerializer.Deserialize<TaskDto>(op.PayloadJson, _json);
                                break;
                            case SyncEntityTypes.Tag:
                                m.Tag = JsonSerializer.Deserialize<TagDto>(op.PayloadJson, _json);
                                break;
                            case SyncEntityTypes.Settings:
                                m.Settings = JsonSerializer.Deserialize<UserSettingsDto>(op.PayloadJson, _json);
                                break;
                        }
                    }
                    mutations.Add(m);
                }

                var pushReq = new SyncPushRequest { DeviceId = settings.DeviceId, Mutations = mutations };
                using var pushResp = await SendAuthorizedAsync(() =>
                    new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/v1/sync")
                    {
                        Content = JsonContent.Create(pushReq, options: _json)
                    });

                if (pushResp.IsSuccessStatusCode)
                {
                    var maxId = pending.Max(p => p.Id);
                    _db.RemovePendingSyncOpsUpTo(maxId);
                }
                else
                {
                    UpdateState(SyncConnectionState.Offline, $"上传失败 ({(int)pushResp.StatusCode})");
                    return;
                }
            }

            // 2. Pull incremental (or full snapshot when _cursorSeq == 0)
            using var pullResp = await SendAuthorizedAsync(() =>
                new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/sync?sinceSeq={_cursorSeq}"));

            if (!pullResp.IsSuccessStatusCode)
            {
                UpdateState(SyncConnectionState.Offline, $"拉取失败 ({(int)pullResp.StatusCode})");
                return;
            }

            var pulled = await pullResp.Content.ReadFromJsonAsync<SyncPullResponse>(_json);
            if (pulled is not null)
            {
                var changed = false;
                if (pulled.IsFullSnapshot)
                {
                    foreach (var tag in pulled.Tags) _db.UpsertTag(tag);
                    foreach (var task in pulled.Tasks) _db.UpsertTask(task);
                    changed = true;
                }
                else if (pulled.Changes.Count > 0)
                {
                    foreach (var c in pulled.Changes)
                    {
                        if (c.EntityType == SyncEntityTypes.Task && c.Task is not null)
                        {
                            _db.UpsertTask(c.Task);
                            changed = true;
                        }
                        else if (c.EntityType == SyncEntityTypes.Tag && c.Tag is not null)
                        {
                            _db.UpsertTag(c.Tag);
                            changed = true;
                        }
                        else if (c.EntityType == SyncEntityTypes.Settings && c.Settings is not null)
                        {
                            settings.RepeatOverdueReminders = c.Settings.RepeatOverdueReminders;
                            settings.ForceExpandOnReminder = c.Settings.ForceExpandOnReminder;
                            settings.CompactTaskCount = c.Settings.CompactTaskCount;
                            _db.SaveSettings(settings);
                            changed = true;
                        }
                    }
                }

                if (pulled.CursorSeq > _cursorSeq)
                {
                    _cursorSeq = pulled.CursorSeq;
                    _db.SetMeta(CursorSeqKey, _cursorSeq.ToString());
                }

                if (changed)
                {
                    DataMergedFromRemote?.Invoke();
                }
            }

            var remaining = _db.GetPendingSyncOpCount();
            UpdateState(
                remaining == 0 ? SyncConnectionState.Online : SyncConnectionState.Offline,
                remaining == 0 ? $"已同步 · {DateTime.Now:HH:mm:ss}" : $"待同步 {remaining} 项");
        }
        catch (Exception)
        {
            var remaining = _db.GetPendingSyncOpCount();
            UpdateState(SyncConnectionState.Offline,
                remaining > 0 ? $"离线（待同步 {remaining}）" : "离线");
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(Func<HttpRequestMessage> requestFactory)
    {
        using var req = requestFactory();
        if (!string.IsNullOrEmpty(_accessToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        }

        var resp = await _http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.Unauthorized && await TryRefreshTokenAsync())
        {
            resp.Dispose();
            using var retry = requestFactory();
            retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            return await _http.SendAsync(retry);
        }
        return resp;
    }

    private async Task<bool> TryRefreshTokenAsync()
    {
        if (string.IsNullOrEmpty(_refreshToken)) return false;
        try
        {
            var settings = _db.LoadSettings();
            var baseUrl = NormalizeUrl(settings.ServerUrl);
            var resp = await _http.PostAsJsonAsync(baseUrl + "/api/v1/auth/refresh", new RefreshRequest
            {
                RefreshToken = _refreshToken,
                DeviceId = settings.DeviceId
            }, _json);

            if (!resp.IsSuccessStatusCode) return false;
            var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(_json);
            if (auth is null) return false;
            SaveTokens(auth.AccessToken, auth.RefreshToken);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task WebSocketLoopAsync(CancellationToken ct)
    {
        var backoffSeconds = 2;
        while (!ct.IsCancellationRequested && IsLoggedIn)
        {
            try
            {
                var settings = _db.LoadSettings();
                var baseUrl = NormalizeUrl(settings.ServerUrl);
                var wsBase = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    ? "wss://" + baseUrl["https://".Length..]
                    : "ws://" + baseUrl["http://".Length..];

                if (string.IsNullOrEmpty(_accessToken))
                {
                    await TryRefreshTokenAsync();
                }

                var uri = new Uri($"{wsBase}/api/v1/ws?access_token={Uri.EscapeDataString(_accessToken ?? string.Empty)}&deviceId={Uri.EscapeDataString(settings.DeviceId)}");
                using var ws = new ClientWebSocket();
                UpdateState(SyncConnectionState.Connecting, "正在连接实时同步...");
                await ws.ConnectAsync(uri, ct);

                backoffSeconds = 2;
                await SyncNowAsync();

                var buffer = new byte[4096];
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    if (result.MessageType == WebSocketMessageType.Text && result.Count > 0)
                    {
                        var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        if (text.Contains("sync_available", StringComparison.OrdinalIgnoreCase))
                        {
                            await SyncNowAsync();
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                UpdateState(SyncConnectionState.Offline, "实时连接断开，重试中...");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                backoffSeconds = Math.Min(30, backoffSeconds * 2);
            }
        }
    }

    private void SaveTokens(string access, string refresh)
    {
        _accessToken = access;
        _refreshToken = refresh;
        _db.SetProtectedSecret(AccessTokenKey, access);
        _db.SetProtectedSecret(RefreshTokenKey, refresh);
    }

    private void UpdateState(SyncConnectionState state, string text)
    {
        State = state;
        StatusText = text;
        StateChanged?.Invoke();
    }

    private static string NormalizeUrl(string url) => (url ?? "http://localhost:5080").Trim().TrimEnd('/');

    public void Dispose()
    {
        StopWebSocket();
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _http.Dispose();
        _syncLock.Dispose();
    }
}
