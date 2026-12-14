using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CloudView.Capture;
using CloudView.Security;
using CloudView.Streaming;

namespace CloudView.TrayApp;

/// <summary>
/// Interactive-session tray host that manages initial setup, persistent sharing visibility,
/// emergency disconnect, and WebRTC screen streaming for Laptop A.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _deviceIdItem;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _sharingToggleItem;
    private readonly DeviceIdentity _identity = new();
    private readonly SessionValidator _validator = new();
    private readonly MonitorManager _monitorManager = new();
    private readonly WebRtcManager _webRtc;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wsSendLock = new(1, 1);
    private readonly string _logPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudView",
        "tray.log"
    );

    private ClientWebSocket? _ws;
    private bool _setupFormOpen;

    private void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            File.AppendAllText(_logPath, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    public TrayApplicationContext(bool startHidden = false)
    {
        var inputPolicy = new InputPolicy(_validator);
        var capture = new ScreenCapture(_monitorManager);
        var processor = new FrameProcessor();
        var connMgr = new ConnectionManager();
        _webRtc = new WebRtcManager(_validator, inputPolicy, _monitorManager, capture, processor, connMgr);

        _webRtc.OnConnectionStateChanged += state =>
        {
            Log($"WebRTC state: {state}");
        };

        _webRtc.OnStreamingError += err =>
        {
            Log($"Streaming error: {err}");
        };

        _webRtc.OnLocalIceCandidate += (sessionId, candidate) =>
        {
            var candStr = candidate.candidate?.StartsWith("candidate:", StringComparison.Ordinal) == true
                ? candidate.candidate
                : $"candidate:{candidate.candidate}";
            Log($"Sending local ICE candidate for {sessionId}");
            _ = SendSignalAsync(new
            {
                type = "ice_candidate",
                session_id = sessionId,
                candidate = new
                {
                    candidate = candStr,
                    sdpMid = candidate.sdpMid ?? "0",
                    sdpMLineIndex = candidate.sdpMLineIndex,
                },
            });
        };

        var initialCfg = _identity.Load();
        _deviceIdItem = new ToolStripMenuItem(
            initialCfg != null && !string.IsNullOrWhiteSpace(initialCfg.DeviceId)
                ? $"Device ID: {initialCfg.DeviceId} (Copy)"
                : "Device ID: Not Configured",
            null,
            (_, _) => CopyDeviceId()
        );
        _statusItem = new ToolStripMenuItem("Status: Initializing...") { Enabled = false };
        _sharingToggleItem = new ToolStripMenuItem("Screen Sharing: ON", null, OnToggleSharing);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_deviceIdItem);
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Configure Device...", null, (_, _) => OpenSetupForm());
        menu.Items.Add(_sharingToggleItem);
        menu.Items.Add("Emergency Disconnect", null, (_, _) => EmergencyDisconnect());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "CloudView Host",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => OpenSetupForm();

        var cfg = _identity.Load();
        if (cfg != null && !string.IsNullOrWhiteSpace(cfg.DeviceId))
        {
            _validator.SetSharingEnabled(cfg.ScreenSharingEnabled);
            UpdateSharingMenuLabel(cfg.ScreenSharingEnabled);
        }

        // Always open the setup/connect screen when launched directly by the user;
        // only start minimized when auto-started with --tray and already configured.
        if (!startHidden || cfg == null || string.IsNullOrWhiteSpace(cfg.DeviceId))
        {
            OpenSetupForm();
        }

        _ = Task.Run(() => RunHostLoopAsync(_cts.Token));
    }

    private void OpenSetupForm()
    {
        if (_setupFormOpen) return;
        _setupFormOpen = true;
        try
        {
            using var form = new SetupForm(_identity);
            if (form.ShowDialog() == DialogResult.OK)
            {
                var cfg = _identity.Load();
                if (cfg != null)
                {
                    _deviceIdItem.Text = $"Device ID: {cfg.DeviceId} (Copy)";
                    _validator.SetSharingEnabled(cfg.ScreenSharingEnabled);
                    UpdateSharingMenuLabel(cfg.ScreenSharingEnabled);
                    UpdateStatus($"Status: Configured ({cfg.DeviceId})");
                }
            }
        }
        finally
        {
            _setupFormOpen = false;
        }
    }

    private void CopyDeviceId()
    {
        var cfg = _identity.Load();
        if (cfg != null && !string.IsNullOrWhiteSpace(cfg.DeviceId))
        {
            Clipboard.SetText(cfg.DeviceId);
        }
    }

    private void OnToggleSharing(object? sender, EventArgs e)
    {
        bool next = !_validator.IsSharingEnabled;
        _validator.SetSharingEnabled(next);
        UpdateSharingMenuLabel(next);
        if (!next)
        {
            _webRtc.StopSession();
        }
    }

    private void EmergencyDisconnect()
    {
        _validator.EndSession();
        _webRtc.StopSession();
        UpdateStatus("Status: Emergency Disconnected");
    }

    private void UpdateSharingMenuLabel(bool enabled)
    {
        _sharingToggleItem.Text = enabled ? "Screen Sharing: ON" : "Screen Sharing: OFF";
    }

    private void UpdateStatus(string text)
    {
        _statusItem.Text = text;
        _trayIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private async Task RunHostLoopAsync(CancellationToken ct)
    {
        using var http = new HttpClient();
        int backoff = 2;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var cfg = _identity.Load();
                if (cfg == null || string.IsNullOrWhiteSpace(cfg.DeviceId))
                {
                    UpdateStatus("Status: Setup Required");
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                var secret = _identity.UnprotectDeviceSecret(cfg);
                var pairUrl = $"{cfg.BackendHttpUrl.TrimEnd('/')}/api/v1/devices/pair";
                var pairResp = await http.PostAsJsonAsync(
                    pairUrl,
                    new { device_id = cfg.DeviceId, device_secret = secret },
                    ct
                );

                if (!pairResp.IsSuccessStatusCode)
                {
                    UpdateStatus("Status: Pair Failed (Retrying)");
                    await Task.Delay(TimeSpan.FromSeconds(backoff), ct);
                    backoff = Math.Min(30, backoff * 2);
                    continue;
                }

                using var pairDoc = await pairResp.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
                var token = pairDoc?.RootElement.GetProperty("device_token").GetString();
                if (string.IsNullOrEmpty(token))
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                backoff = 2;
                _ws?.Dispose();
                _ws = new ClientWebSocket();
                var wsUri = new Uri(
                    $"{cfg.BackendWsUrl.TrimEnd('/')}/api/v1/ws/host/{Uri.EscapeDataString(cfg.DeviceId)}?token={Uri.EscapeDataString(token)}"
                );
                await _ws.ConnectAsync(wsUri, ct);
                UpdateStatus($"Status: Online ({cfg.DeviceId})");

                using var hbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var hbTask = RunHeartbeatAsync(hbCts.Token);

                var buffer = new byte[64 * 1024];
                while (_ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(buffer, ct);
                        if (result.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close) break;
                    var json = Encoding.UTF8.GetString(ms.ToArray());
                    try
                    {
                        await HandleSignalAsync(json);
                    }
                    catch (Exception sigEx)
                    {
                        Log($"Signal error: {sigEx}");
                    }
                }

                hbCts.Cancel();
                await hbTask;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Host loop error: {ex}");
                UpdateStatus("Status: Reconnecting...");
                _webRtc.StopSession();
                await Task.Delay(TimeSpan.FromSeconds(backoff), ct);
                backoff = Math.Min(30, backoff * 2);
            }
        }
    }

    private async Task RunHeartbeatAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var monitors = _monitorManager.GetConnectedMonitors();
            await SendSignalAsync(new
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
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task HandleSignalAsync(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        if (!doc.RootElement.TryGetProperty("type", out var typeProp)) return;

        var msgType = typeProp.GetString();
        Log($"Received signal: {msgType}");
        switch (msgType)
        {
            case "session_request":
            {
                var sid = doc.RootElement.GetProperty("session_id").GetString() ?? "";
                bool cursorEnabled = doc.RootElement.TryGetProperty("cursor_enabled", out var cur) && cur.GetBoolean();
                _validator.TryStartSession(sid, cursorEnabled);
                UpdateStatus($"Status: Session Active ({sid[..Math.Min(8, sid.Length)]})");
                break;
            }
            case "offer":
            {
                var sid = doc.RootElement.GetProperty("session_id").GetString() ?? "";
                var sdp = doc.RootElement.GetProperty("sdp").GetString() ?? "";
                Log($"Handling SDP offer for {sid} (len={sdp.Length})");
                var answerSdp = await _webRtc.HandleOfferAsync(sid, sdp);
                Log($"Sending SDP answer for {sid} (len={answerSdp.Length})");
                await SendSignalAsync(new { type = "answer", session_id = sid, sdp = answerSdp });
                break;
            }
            case "ice_candidate":
            {
                if (doc.RootElement.TryGetProperty("candidate", out var cand))
                {
                    _webRtc.AddRemoteIceCandidate(cand.GetRawText());
                }
                break;
            }
            case "monitor_select":
            {
                var mon = doc.RootElement.GetProperty("monitor_id").GetString() ?? "PRIMARY";
                _webRtc.SetActiveMonitor(mon);
                break;
            }
            case "session_terminated":
            {
                var sid = doc.RootElement.TryGetProperty("session_id", out var sp) ? sp.GetString() : null;
                _validator.EndSession(sid);
                _webRtc.StopSession();
                UpdateStatus("Status: Online (Waiting)");
                break;
            }
        }
    }

    private async Task SendSignalAsync(object payload)
    {
        if (_ws == null || _ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        await _wsSendLock.WaitAsync();
        try
        {
            if (_ws != null && _ws.State == WebSocketState.Open)
            {
                await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
        }
        finally
        {
            _wsSendLock.Release();
        }
    }

    private void ExitApplication()
    {
        _cts.Cancel();
        _webRtc.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        ExitThread();
    }
}
