namespace CloudView.Streaming;

public sealed record IceServerConfig(
    string[] Urls,
    string? Username = null,
    string? Credential = null
);

/// <summary>
/// Manages STUN/TURN ICE server configuration and adaptive network quality parameters.
/// </summary>
public sealed class ConnectionManager
{
    private readonly List<IceServerConfig> _iceServers =
    [
        new IceServerConfig(["stun:stun.l.google.com:19302", "stun:stun1.l.google.com:19302"]),
    ];

    public IReadOnlyList<IceServerConfig> IceServers => _iceServers;

    public void ConfigureTurnServer(string turnUrl, string username, string credential)
    {
        if (string.IsNullOrWhiteSpace(turnUrl)) return;
        _iceServers.Add(new IceServerConfig([turnUrl], username, credential));
    }

    public (int BitrateKbps, int Fps) ComputeAdaptiveProfile(int measuredRttMs, double packetLossRate)
    {
        if (packetLossRate > 0.05 || measuredRttMs > 300)
        {
            return (800, 15);
        }
        if (packetLossRate > 0.02 || measuredRttMs > 150)
        {
            return (1500, 24);
        }
        return (3000, 30);
    }
}
