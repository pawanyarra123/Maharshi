using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CloudView.Capture;

public sealed record CapturedFrame(
    byte[] BgraData,
    int Width,
    int Height,
    long TimestampMs
);

/// <summary>
/// Captures desktop frames from the interactive Windows session without altering display settings.
/// </summary>
public sealed class ScreenCapture : IDisposable
{
    private readonly MonitorManager _monitorManager;
    private bool _disposed;

    public ScreenCapture(MonitorManager monitorManager)
    {
        _monitorManager = monitorManager;
    }

    public CapturedFrame? CaptureMonitor(string monitorId)
    {
        if (_disposed) return null;

        var boundsMap = _monitorManager.GetMonitorBoundsMap();
        if (!boundsMap.TryGetValue(monitorId, out var bounds))
        {
            if (!boundsMap.TryGetValue("PRIMARY", out bounds))
            {
                return null;
            }
        }

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(
            bounds.Left,
            bounds.Top,
            0,
            0,
            new Size(bounds.Width, bounds.Height),
            CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt
        );

        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var bmpData = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int byteCount = Math.Abs(bmpData.Stride) * bitmap.Height;
            var buffer = new byte[byteCount];
            Marshal.Copy(bmpData.Scan0, buffer, 0, byteCount);
            return new CapturedFrame(buffer, bitmap.Width, bitmap.Height, Environment.TickCount64);
        }
        finally
        {
            bitmap.UnlockBits(bmpData);
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
