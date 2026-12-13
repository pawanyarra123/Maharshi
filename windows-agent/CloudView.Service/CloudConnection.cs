using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CloudView.Capture;
using CloudView.Security;

namespace CloudView.Service;

/// <summary>
/// Manages authenticated HTTPS pairing, periodic heartbeats, and WebSocket signalling with Railway backend.
/// </summary>
public sealed class CloudConnection : IDisposable
{
    private readonly HttpClient _http = new();
    private ClientWebSocket? _ws;
    private string? _deviceToken;

    public async Task<bool> PairAsync(HostConfiguration config, string deviceSecret, CancellationToken ct)
    {
        var url = $"{config.BackendHttpUrl.TrimEnd('/')}/api/v1/devices/pair";
        var resp = await _http.PostAsJsonAsync(
            url,
            new { device_id = config.DeviceId, device_secret = deviceSecret },
            ct
        );

        if (!resp.IsSuccessStatusCode)
        {
            return false;
        }

        using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        if (doc != null && doc.RootElement.TryGetProperty("device_token", out var tok))
        {
            _deviceToken = tok.GetString();
            return !string.IsNullOrEmpty(_deviceToken);
        }
        return false;
    }

    public async Task ConnectSignalingAsync(
        HostConfiguration config,
        Func<JsonDocument, Task> onSignalMessage,
        CancellationToken ct
    )
    {
        if (string.IsNullOrEmpty(_deviceToken))
        {
            throw new InvalidOperationException("Device must pair before connecting WebSocket.");
        }

        _ws?.Dispose();
        _ws = new ClientWebSocket();
        var wsUri = new Uri(
            $"{config.BackendWsUrl.TrimEnd('/')}/api/v1/ws/host/{Uri.EscapeDataString(config.DeviceId)}?token={Uri.EscapeDataString(_deviceToken)}"
        );

        await _ws.ConnectAsync(wsUri, ct);

        var buffer = new byte[16 * 1024];
        while (_ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var result = await _ws.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }
            var json = Encoding.UTF8.GetString(buffer, 0, result.Count);
            using var doc = JsonDocument.Parse(json);
            await onSignalMessage(doc);
        }
    }

    public async Task SendHeartbeatAsync(IReadOnlyList<MonitorDescriptor> monitors, CancellationToken ct)
    {
        if (_ws == null || _ws.State != WebSocketState.Open) return;

        var payload = JsonSerializer.Serialize(new
        {
            type = "heartbeat",
            os_info = Environment.OSVersion.VersionString,
            monitors = monitors.Select(m => new
            {
                id = m.Id,
                name = m.Name,
                width = m.Width,
                height = m.Height,
                primary = m.Primary,
            }),
        });

        var bytes = Encoding.UTF8.GetBytes(payload);
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    public void Dispose()
    {
        _ws?.Dispose();
        _http.Dispose();
    }
}
