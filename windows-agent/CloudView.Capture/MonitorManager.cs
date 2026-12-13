using CloudView.Security;

namespace CloudView.Capture;

public sealed record MonitorDescriptor(
    string Id,
    string Name,
    int Left,
    int Top,
    int Width,
    int Height,
    bool Primary
);

/// <summary>
/// Enumerates connected Windows displays without altering resolution or desktop layout.
/// </summary>
public sealed class MonitorManager
{
    public IReadOnlyList<MonitorDescriptor> GetConnectedMonitors()
    {
        var screens = Screen.AllScreens;
        var list = new List<MonitorDescriptor>(screens.Length);
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            list.Add(new MonitorDescriptor(
                Id: $"DISPLAY{i + 1}",
                Name: s.DeviceName,
                Left: s.Bounds.Left,
                Top: s.Bounds.Top,
                Width: s.Bounds.Width,
                Height: s.Bounds.Height,
                Primary: s.Primary
            ));
        }
        return list;
    }

    public IReadOnlyDictionary<string, MonitorBounds> GetMonitorBoundsMap()
    {
        var monitors = GetConnectedMonitors();
        var map = new Dictionary<string, MonitorBounds>(StringComparer.OrdinalIgnoreCase);
        MonitorDescriptor? primary = null;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

        foreach (var m in monitors)
        {
            map[m.Id] = new MonitorBounds(m.Id, m.Left, m.Top, m.Width, m.Height);
            if (m.Primary) primary = m;
            minX = Math.Min(minX, m.Left);
            minY = Math.Min(minY, m.Top);
            maxX = Math.Max(maxX, m.Left + m.Width);
            maxY = Math.Max(maxY, m.Top + m.Height);
        }

        if (primary != null)
        {
            map["PRIMARY"] = new MonitorBounds("PRIMARY", primary.Left, primary.Top, primary.Width, primary.Height);
        }

        if (monitors.Count > 0)
        {
            map["COMBINED"] = new MonitorBounds("COMBINED", minX, minY, maxX - minX, maxY - minY);
        }

        return map;
    }
}
