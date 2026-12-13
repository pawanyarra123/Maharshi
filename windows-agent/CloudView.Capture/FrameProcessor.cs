using System.Security.Cryptography;

namespace CloudView.Capture;

/// <summary>
/// Validates captured frames, detects unchanged frames, and tracks capture latency.
/// </summary>
public sealed class FrameProcessor
{
    private byte[]? _lastFrameHash;

    public double AverageCaptureIntervalMs { get; private set; }
    private long _lastTimestampMs;

    public bool ShouldEncodeFrame(CapturedFrame frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || frame.BgraData.Length == 0)
        {
            return false;
        }

        if (_lastTimestampMs > 0)
        {
            var delta = frame.TimestampMs - _lastTimestampMs;
            AverageCaptureIntervalMs = AverageCaptureIntervalMs == 0
                ? delta
                : (AverageCaptureIntervalMs * 0.8) + (delta * 0.2);
        }
        _lastTimestampMs = frame.TimestampMs;

        var hash = SHA256.HashData(frame.BgraData);
        if (_lastFrameHash != null && hash.AsSpan().SequenceEqual(_lastFrameHash))
        {
            return false;
        }

        _lastFrameHash = hash;
        return true;
    }

    public void Reset()
    {
        _lastFrameHash = null;
        _lastTimestampMs = 0;
        AverageCaptureIntervalMs = 0;
    }
}
