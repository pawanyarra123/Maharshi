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
/// Captures desktop frames from the interactive Windows session using Win32 BitBlt
/// (SRCCOPY | CAPTUREBLT) so standard, layered, and DWM-composited windows are included.
/// </summary>
public sealed class ScreenCapture : IDisposable
{
    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;

    private readonly MonitorManager _monitorManager;
    private readonly DxgiScreenDuplicator _dxgi = new();
    private bool _disposed;

    public ScreenCapture(MonitorManager monitorManager)
    {
        _monitorManager = monitorManager;
    }

    public CapturedFrame? CaptureMonitor(string monitorId)
    {
        if (_disposed) return null;

        var monitors = _monitorManager.GetConnectedMonitors();
        if (!string.Equals(monitorId, "COMBINED", StringComparison.OrdinalIgnoreCase))
        {
            var target = monitors.FirstOrDefault(m => string.Equals(m.Id, monitorId, StringComparison.OrdinalIgnoreCase))
                ?? monitors.FirstOrDefault(m => m.Primary)
                ?? monitors.FirstOrDefault();

            var dxgiFrame = _dxgi.TryCapture(target?.Name);
            if (dxgiFrame != null)
            {
                return dxgiFrame;
            }
        }

        var boundsMap = _monitorManager.GetMonitorBoundsMap();
        if (!boundsMap.TryGetValue(monitorId, out var bounds))
        {
            if (!boundsMap.TryGetValue("PRIMARY", out bounds))
            {
                return null;
            }
        }

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            IntPtr hdcDest = graphics.GetHdc();
            IntPtr hdcSrc = GetDC(IntPtr.Zero);
            try
            {
                BitBlt(
                    hdcDest,
                    0,
                    0,
                    bounds.Width,
                    bounds.Height,
                    hdcSrc,
                    bounds.Left,
                    bounds.Top,
                    SRCCOPY | CAPTUREBLT
                );
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdcSrc);
                graphics.ReleaseHdc(hdcDest);
            }
        }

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
        _dxgi.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        int dwRop
    );
}
