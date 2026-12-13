using System.Runtime.InteropServices;
using System.Text.Json;

namespace CloudView.Security;

public sealed record CursorMoveCommand(string Type, double X, double Y, string MonitorId);

public sealed record MonitorBounds(string Id, int Left, int Top, int Width, int Height);

/// <summary>
/// Enforces movement-only remote cursor policy on the Windows host.
/// Independently rejects clicks, scrolling, keyboard, clipboard, and command payloads.
/// </summary>
public sealed class InputPolicy
{
    private readonly SessionValidator _validator;
    private readonly Func<int, int, bool> _moveCursorAction;
    private long _lastMoveTicks;
    private const long MinIntervalMs = 8;

    public InputPolicy(SessionValidator validator, Func<int, int, bool>? moveCursorAction = null)
    {
        _validator = validator;
        _moveCursorAction = moveCursorAction ?? SetCursorPos;
    }

    public bool TryProcessInputMessage(
        string sessionId,
        string rawJson,
        IReadOnlyDictionary<string, MonitorBounds> monitors,
        out string rejectionReason
    )
    {
        rejectionReason = string.Empty;

        if (!_validator.CanMoveCursor(sessionId))
        {
            rejectionReason = "Cursor movement is not authorized for this session.";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch (JsonException)
        {
            rejectionReason = "Malformed input payload.";
            return false;
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("type", out var typeProp))
            {
                rejectionReason = "Missing input type.";
                return false;
            }

            var msgType = typeProp.GetString();
            // Strictly allow cursor_move only; reject clicks, wheel, keyboard, clipboard, shell, etc.
            if (!string.Equals(msgType, "cursor_move", StringComparison.Ordinal))
            {
                rejectionReason = $"Input operation '{msgType}' is blocked by host policy.";
                return false;
            }

            if (!doc.RootElement.TryGetProperty("x", out var xProp)
                || !doc.RootElement.TryGetProperty("y", out var yProp)
                || !xProp.TryGetDouble(out var normX)
                || !yProp.TryGetDouble(out var normY))
            {
                rejectionReason = "Invalid cursor coordinates.";
                return false;
            }

            if (double.IsNaN(normX) || double.IsNaN(normY) || normX < 0.0 || normX > 1.0 || normY < 0.0 || normY > 1.0)
            {
                rejectionReason = "Normalized coordinates out of range [0, 1].";
                return false;
            }

            var monitorId = doc.RootElement.TryGetProperty("monitor_id", out var monProp)
                ? monProp.GetString() ?? "PRIMARY"
                : "PRIMARY";

            if (!TryResolveTargetMonitor(monitors, monitorId, out var bounds))
            {
                rejectionReason = "Target monitor not found.";
                return false;
            }

            var nowMs = Environment.TickCount64;
            if (nowMs - _lastMoveTicks < MinIntervalMs)
            {
                rejectionReason = "Rate limited.";
                return false;
            }
            _lastMoveTicks = nowMs;

            var targetX = bounds.Left + (int)Math.Round(normX * Math.Max(0, bounds.Width - 1));
            var targetY = bounds.Top + (int)Math.Round(normY * Math.Max(0, bounds.Height - 1));
            return _moveCursorAction(targetX, targetY);
        }
    }

    private static bool TryResolveTargetMonitor(
        IReadOnlyDictionary<string, MonitorBounds> monitors,
        string monitorId,
        out MonitorBounds bounds
    )
    {
        if (monitors.TryGetValue(monitorId, out bounds!))
        {
            return true;
        }
        if (monitors.Count > 0)
        {
            bounds = monitors.Values.First();
            return true;
        }
        bounds = default!;
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);
}
