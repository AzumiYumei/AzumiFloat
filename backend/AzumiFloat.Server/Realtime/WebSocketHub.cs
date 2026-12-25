using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AzumiFloat.Shared.Models;

namespace AzumiFloat.Server.Realtime;

public sealed class WebSocketHub
{
    private sealed record Connection(WebSocket Socket, string? DeviceId);

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, Connection>> _connections = new();
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public async Task HandleConnectionAsync(Guid userId, string? deviceId, WebSocket socket, CancellationToken ct)
    {
        var connId = Guid.NewGuid().ToString("N");
        var userBucket = _connections.GetOrAdd(userId, _ => new ConcurrentDictionary<string, Connection>());
        userBucket[connId] = new Connection(socket, deviceId);

        var buffer = new byte[4096];
        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                // Simple ping/pong echo support for keepalive
                if (result.MessageType == WebSocketMessageType.Text && result.Count > 0)
                {
                    var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    if (text.Contains("ping", StringComparison.OrdinalIgnoreCase))
                    {
                        var pong = Encoding.UTF8.GetBytes("{\"type\":\"pong\"}");
                        await socket.SendAsync(new ArraySegment<byte>(pong), WebSocketMessageType.Text, true, ct);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            if (userBucket.TryRemove(connId, out _) && userBucket.IsEmpty)
            {
                _connections.TryRemove(userId, out _);
            }

            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closing", CancellationToken.None);
                }
                catch
                {
                }
            }
            socket.Dispose();
        }
    }

    public async Task BroadcastToUserAsync(Guid userId, WsEventDto evt, string? excludeDeviceId = null)
    {
        if (!_connections.TryGetValue(userId, out var userBucket) || userBucket.IsEmpty)
        {
            return;
        }

        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt, _jsonOptions));
        var segment = new ArraySegment<byte>(payload);

        foreach (var (connId, conn) in userBucket.ToArray())
        {
            if (!string.IsNullOrEmpty(excludeDeviceId) &&
                string.Equals(conn.DeviceId, excludeDeviceId, StringComparison.Ordinal))
            {
                continue;
            }

            if (conn.Socket.State != WebSocketState.Open)
            {
                userBucket.TryRemove(connId, out _);
                continue;
            }

            try
            {
                await conn.Socket.SendAsync(segment, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
                userBucket.TryRemove(connId, out _);
            }
        }
    }
}
