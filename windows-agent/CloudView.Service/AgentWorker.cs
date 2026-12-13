using System.Text.Json;
using CloudView.Capture;
using CloudView.Security;
using CloudView.Streaming;

namespace CloudView.Service;

/// <summary>
/// Windows Background Service worker that pairs Laptop A, maintains heartbeats with automatic
/// reconnection, and dispatches authorized remote sessions.
/// </summary>
public sealed class AgentWorker : BackgroundService
{
    private readonly ILogger<AgentWorker> _logger;
    private readonly DeviceIdentity _identity;
    private readonly SessionValidator _sessionValidator;
    private readonly MonitorManager _monitorManager;
    private readonly WebRtcManager _webRtcManager;
    private readonly CloudConnection _cloud;

    public AgentWorker(
        ILogger<AgentWorker> logger,
        DeviceIdentity identity,
        SessionValidator sessionValidator,
        MonitorManager monitorManager,
        WebRtcManager webRtcManager,
        CloudConnection cloud
    )
    {
        _logger = logger;
        _identity = identity;
        _sessionValidator = sessionValidator;
        _monitorManager = monitorManager;
        _webRtcManager = webRtcManager;
        _cloud = cloud;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int backoffSeconds = 2;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var config = _identity.Load();
                if (config == null || string.IsNullOrEmpty(config.DeviceId))
                {
                    _logger.LogWarning("CloudView device configuration not found. Waiting for initial setup...");
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    continue;
                }

                var secret = _identity.UnprotectDeviceSecret(config);
                if (!await _cloud.PairAsync(config, secret, stoppingToken))
                {
                    _logger.LogWarning("Device pairing failed. Retrying in {Seconds}s", backoffSeconds);
                    await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), stoppingToken);
                    backoffSeconds = Math.Min(60, backoffSeconds * 2);
                    continue;
                }

                backoffSeconds = 2;
                _logger.LogInformation("CloudView host {DeviceId} paired. Service monitoring active.", config.DeviceId);

                // Interactive desktop WebSocket signalling and screen capture are handled by
                // CloudView.TrayApp in the user session (Session 1+), avoiding Session 0 WinDisc.
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cloud connection interrupted. Reconnecting in {Seconds}s", backoffSeconds);
                _webRtcManager.StopStreamingLoop();
                _sessionValidator.EndSession();
                await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), stoppingToken);
                backoffSeconds = Math.Min(60, backoffSeconds * 2);
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var monitors = _monitorManager.GetConnectedMonitors();
            await _cloud.SendHeartbeatAsync(monitors, ct);
            await Task.Delay(TimeSpan.FromSeconds(20), ct);
        }
    }

    private Task HandleSignalingMessageAsync(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("type", out var typeProp))
        {
            return Task.CompletedTask;
        }

        var msgType = typeProp.GetString();
        switch (msgType)
        {
            case "heartbeat_ack":
                if (doc.RootElement.TryGetProperty("screen_sharing_enabled", out var sharingProp))
                {
                    bool enabled = sharingProp.GetBoolean();
                    _sessionValidator.SetSharingEnabled(enabled);
                    if (!enabled) _webRtcManager.StopStreamingLoop();
                }
                break;

            case "session_request":
                if (doc.RootElement.TryGetProperty("session_id", out var sidProp))
                {
                    var sessionId = sidProp.GetString() ?? string.Empty;
                    bool cursorEnabled = doc.RootElement.TryGetProperty("cursor_enabled", out var curProp)
                        && curProp.GetBoolean();
                    if (_sessionValidator.TryStartSession(sessionId, cursorEnabled))
                    {
                        _logger.LogInformation("Started authorized session {SessionId}", sessionId);
                    }
                }
                break;

            case "monitor_select":
                if (doc.RootElement.TryGetProperty("monitor_id", out var monProp))
                {
                    _webRtcManager.SetActiveMonitor(monProp.GetString() ?? "PRIMARY");
                }
                break;

            case "session_terminated":
                var terminatedId = doc.RootElement.TryGetProperty("session_id", out var termProp)
                    ? termProp.GetString()
                    : null;
                _sessionValidator.EndSession(terminatedId);
                _webRtcManager.StopStreamingLoop();
                _logger.LogInformation("Terminated remote session {SessionId}", terminatedId);
                break;
        }

        return Task.CompletedTask;
    }
}
