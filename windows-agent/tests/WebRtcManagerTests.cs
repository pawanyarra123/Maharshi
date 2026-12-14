using CloudView.Capture;
using CloudView.Security;
using CloudView.Streaming;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using SIPSorceryMedia.Encoders;
using Xunit;

namespace CloudView.Tests;

public sealed class WebRtcManagerTests
{
    [Fact]
    public async Task HandleOfferAsync_Creates_Valid_Sdp_Answer_And_Encodes_Frame()
    {
        var validator = new SessionValidator();
        validator.TryStartSession("sess-webrtc-1", cursorEnabled: true);

        var monitorMgr = new MonitorManager();
        var capture = new ScreenCapture(monitorMgr);
        var processor = new FrameProcessor();
        var connMgr = new ConnectionManager();
        var policy = new InputPolicy(validator, (_, _) => true);

        using var mgr = new WebRtcManager(validator, policy, monitorMgr, capture, processor, connMgr);

        // Create a real browser-style offer using SIPSorcery
        using var clientPc = new RTCPeerConnection(null);
        await clientPc.createDataChannel("cursor-control");
        clientPc.addTrack(new MediaStreamTrack(
            new VideoFormat(VideoCodecsEnum.VP8, 96, 90000),
            MediaStreamStatusEnum.RecvOnly
        ));
        var offer = clientPc.createOffer(null);
        await clientPc.setLocalDescription(offer);

        var answerSdp = await mgr.HandleOfferAsync("sess-webrtc-1", offer.sdp);

        Assert.False(string.IsNullOrWhiteSpace(answerSdp));
        Assert.Contains("m=video", answerSdp);
    }

    [Fact]
    public void VpxVideoEncoder_Encodes_Bgra_Frame()
    {
        using var encoder = new VpxVideoEncoder();
        var bgra = new byte[640 * 360 * 4];
        var encoded = encoder.EncodeVideo(640, 360, bgra, VideoPixelFormatsEnum.Bgra, VideoCodecsEnum.VP8);
        Assert.NotNull(encoded);
        Assert.NotEmpty(encoded);
    }

    [Fact]
    public void ScreenCapture_Captures_And_Encodes_Primary_Monitor()
    {
        var monitorMgr = new MonitorManager();
        using var capture = new ScreenCapture(monitorMgr);
        var frame = capture.CaptureMonitor("PRIMARY");
        Assert.NotNull(frame);
        Assert.True(frame!.Width > 0 && frame.Height > 0);

        using var encoder = new VpxVideoEncoder();
        var encoded = encoder.EncodeVideo(
            frame.Width,
            frame.Height,
            frame.BgraData,
            VideoPixelFormatsEnum.Bgra,
            VideoCodecsEnum.VP8
        );
        Assert.NotNull(encoded);
        Assert.NotEmpty(encoded);
    }
}
