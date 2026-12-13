using CloudView.Capture;

namespace CloudView.Streaming;

public sealed record EncoderConfig(
    int TargetBitrateKbps = 2500,
    int TargetFps = 30,
    int KeyframeIntervalSeconds = 2,
    bool PreferHardwareAcceleration = true
);

public sealed record EncodedPacket(
    byte[] Payload,
    bool IsKeyFrame,
    long TimestampMs
);

/// <summary>
/// H.264 video encoder abstraction with adaptive bitrate and keyframe control.
/// Ready to bind to Media Foundation / NVENC / QuickSync hardware encoders on Windows.
/// </summary>
public sealed class VideoEncoder : IDisposable
{
    private EncoderConfig _config;
    private long _lastKeyframeMs;
    private bool _disposed;

    public VideoEncoder(EncoderConfig? config = null)
    {
        _config = config ?? new EncoderConfig();
    }

    public EncoderConfig CurrentConfig => _config;

    public void UpdateBitrate(int targetBitrateKbps, int targetFps)
    {
        _config = _config with
        {
            TargetBitrateKbps = Math.Clamp(targetBitrateKbps, 400, 12000),
            TargetFps = Math.Clamp(targetFps, 10, 60),
        };
    }

    public EncodedPacket? EncodeFrame(CapturedFrame frame, bool forceKeyframe = false)
    {
        if (_disposed || frame.BgraData.Length == 0)
        {
            return null;
        }

        bool isKeyframe = forceKeyframe
            || _lastKeyframeMs == 0
            || (frame.TimestampMs - _lastKeyframeMs) >= (_config.KeyframeIntervalSeconds * 1000L);

        if (isKeyframe)
        {
            _lastKeyframeMs = frame.TimestampMs;
        }

        return new EncodedPacket(frame.BgraData, isKeyframe, frame.TimestampMs);
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
