namespace CloudView.Security;

/// <summary>
/// Tracks and validates the active authorized remote session on Laptop A.
/// </summary>
public sealed class SessionValidator
{
    private readonly object _sync = new();
    private string? _activeSessionId;
    private bool _cursorEnabled;
    private bool _sharingEnabled = true;

    public bool IsSharingEnabled
    {
        get { lock (_sync) return _sharingEnabled; }
    }

    public string? ActiveSessionId
    {
        get { lock (_sync) return _activeSessionId; }
    }

    public void SetSharingEnabled(bool enabled)
    {
        lock (_sync)
        {
            _sharingEnabled = enabled;
            if (!enabled)
            {
                _activeSessionId = null;
                _cursorEnabled = false;
            }
        }
    }

    public bool TryStartSession(string sessionId, bool cursorEnabled)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        lock (_sync)
        {
            if (!_sharingEnabled)
            {
                return false;
            }
            _activeSessionId = sessionId;
            _cursorEnabled = cursorEnabled;
            return true;
        }
    }

    public void EndSession(string? sessionId = null)
    {
        lock (_sync)
        {
            if (sessionId == null || _activeSessionId == sessionId)
            {
                _activeSessionId = null;
                _cursorEnabled = false;
            }
        }
    }

    public bool CanMoveCursor(string sessionId)
    {
        lock (_sync)
        {
            return _sharingEnabled
                && _cursorEnabled
                && _activeSessionId != null
                && string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal);
        }
    }
}
