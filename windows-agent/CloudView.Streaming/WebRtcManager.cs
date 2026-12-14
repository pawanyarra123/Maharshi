
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using CloudView.Capture;
using CloudView.Security;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using SIPSorceryMedia.Encoders;

namespace CloudView.Streaming;

public sealed class WebRtcManager : IDisposable
{
    private readonly SessionValidator _sessionValidator;
    private readonly InputPolicy _inputPolicy;
    private readonly MonitorManager _monitorManager;
    private readonly ScreenCapture _screenCapture;
    private readonly FrameProcessor _frameProcessor;
    private readonly ConnectionManager _connectionManager;

    private RTCPeerConnection? _peerConnection;
    private VpxVideoEncoder? _vpxEncoder;
    private CancellationTokenSource? _captureCts;

    private readonly object _iceLock = new();
    private readonly List<string> _pendingIceCandidates = new();

    private bool _remoteDescriptionSet;

    public string ActiveMonitorId { get; private set; } = "PRIMARY";

    public event Action<string, RTCIceCandidate>? OnLocalIceCandidate;

    public event Action<string>? OnConnectionStateChanged;

    public event Action<string>? OnStreamingError;

    public WebRtcManager(
        SessionValidator sessionValidator,
        InputPolicy inputPolicy,
        MonitorManager monitorManager,
        ScreenCapture screenCapture,
        FrameProcessor frameProcessor,
        ConnectionManager connectionManager
    )
    {
        _sessionValidator = sessionValidator;
        _inputPolicy = inputPolicy;
        _monitorManager = monitorManager;
        _screenCapture = screenCapture;
        _frameProcessor = frameProcessor;
        _connectionManager = connectionManager;
    }

    public void SetActiveMonitor(string monitorId)
    {
        if (!string.IsNullOrWhiteSpace(monitorId))
        {
            ActiveMonitorId = monitorId;
            _frameProcessor.Reset();
        }
    }

    public async Task<string> HandleOfferAsync(
        string sessionId,
        string offerSdp
    )
    {
        StopSession();

        lock (_iceLock)
        {
            _remoteDescriptionSet = false;
        }

        if (string.IsNullOrWhiteSpace(offerSdp))
        {
            throw new ArgumentException("Offer SDP is empty.");
        }

        var iceServers = _connectionManager.IceServers
            .SelectMany(server =>
                server.Urls.Select(url => new RTCIceServer
                {
                    urls = url,
                    username = server.Username,
                    credential = server.Credential,
                })
            )
            .ToList();

        var pc = new RTCPeerConnection(
            new RTCConfiguration
            {
                iceServers = iceServers,
            }
        );

        _peerConnection = pc;
        _vpxEncoder = new VpxVideoEncoder();

        var videoTrack = new MediaStreamTrack(
            new VideoFormat(
                VideoCodecsEnum.VP8,
                96,
                90000
            ),
            MediaStreamStatusEnum.SendOnly
        );

        pc.addTrack(videoTrack);

        pc.onicecandidate += candidate =>
        {
            if (candidate != null)
            {
                Console.WriteLine(
                    "[WebRTC] Local ICE candidate generated."
                );

                OnLocalIceCandidate?.Invoke(
                    sessionId,
                    candidate
                );
            }
        };

        pc.onconnectionstatechange += state =>
        {
            Console.WriteLine(
                $"[WebRTC] Connection state: {state}"
            );

            OnConnectionStateChanged?.Invoke(
                state.ToString()
            );

            if (state == RTCPeerConnectionState.connected)
            {
                Console.WriteLine(
                    "[WebRTC] Peer connected. Starting screen capture."
                );

                StartStreamingLoop(sessionId);
            }
            else if (
                state == RTCPeerConnectionState.failed ||
                state == RTCPeerConnectionState.closed ||
                state == RTCPeerConnectionState.disconnected
            )
            {
                StopStreamingLoop();
            }
        };

        pc.ondatachannel += dc =>
        {
            Console.WriteLine(
                "[WebRTC] Data channel received."
            );

            dc.onmessage += (_, _, data) =>
            {
                try
                {
                    var raw = Encoding.UTF8.GetString(data);

                    var bounds = _monitorManager
                        .GetMonitorBoundsMap();

                    _inputPolicy.TryProcessInputMessage(
                        sessionId,
                        raw,
                        bounds,
                        out _
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[WebRTC] Data channel error: {ex.Message}"
                    );
                }
            };
        };

        var setResult = pc.setRemoteDescription(
            new RTCSessionDescriptionInit
            {
                type = RTCSdpType.offer,
                sdp = offerSdp,
            }
        );

        if (setResult != SetDescriptionResultEnum.OK)
        {
            throw new InvalidOperationException(
                $"Failed to set remote SDP offer: {setResult}"
            );
        }

        lock (_iceLock)
        {
            _remoteDescriptionSet = true;
        }

        Console.WriteLine(
            "[WebRTC] Remote offer successfully applied."
        );

        // Process candidates that arrived before the offer.
        FlushPendingIceCandidates();

        var answer = pc.createAnswer(null);

        await pc.setLocalDescription(answer);

        Console.WriteLine(
            "[WebRTC] Local SDP answer created."
        );

        return pc.localDescription?.sdp.ToString()
            ?? answer.sdp;
    }

    public void AddRemoteIceCandidate(string candidateJson)
    {
        if (string.IsNullOrWhiteSpace(candidateJson))
            return;

        lock (_iceLock)
        {
            if (!_remoteDescriptionSet || _peerConnection == null)
            {
                _pendingIceCandidates.Add(candidateJson);

                Console.WriteLine(
                    "[WebRTC] Remote ICE candidate queued."
                );

                return;
            }
        }

        AddIceCandidateInternal(candidateJson);
    }

    private void FlushPendingIceCandidates()
    {
        List<string> candidates;

        lock (_iceLock)
        {
            candidates = new List<string>(
                _pendingIceCandidates
            );

            _pendingIceCandidates.Clear();
        }

        foreach (var candidate in candidates)
        {
            AddIceCandidateInternal(candidate);
        }
    }

    private void AddIceCandidateInternal(string candidateJson)
    {
        try
        {
            if (
                RTCIceCandidateInit.TryParse(
                    candidateJson,
                    out var candidate
                )
            )
            {
                _peerConnection?.addIceCandidate(candidate);

                Console.WriteLine(
                    "[WebRTC] Remote ICE candidate added."
                );
            }
            else
            {
                Console.WriteLine(
                    "[WebRTC] Invalid remote ICE candidate JSON."
                );
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                $"[WebRTC] ICE candidate error: {ex.Message}"
            );
        }
    }

    public void StartStreamingLoop(string sessionId)
    {
        StopStreamingLoop();

        _captureCts = new CancellationTokenSource();

        var ct = _captureCts.Token;

        _ = Task.Run(async () =>
        {
            const int targetFps = 25;
            int framesSent = 0;
            int ticksSinceSend = 0;

            while (
                !ct.IsCancellationRequested &&
                _sessionValidator.ActiveSessionId == sessionId
            )
            {
                try
                {
                    var frame = _screenCapture.CaptureMonitor(
                        ActiveMonitorId
                    );

                    bool changed = frame != null && _frameProcessor.ShouldEncodeFrame(frame);
                    bool forceRefresh = framesSent < 5 || ticksSinceSend >= 15;

                    if (
                        frame != null &&
                        (changed || forceRefresh) &&
                        _vpxEncoder != null &&
                        _peerConnection != null
                    )
                    {
                        var encoded = _vpxEncoder.EncodeVideo(
                            frame.Width,
                            frame.Height,
                            frame.BgraData,
                            VideoPixelFormatsEnum.Bgra,
                            VideoCodecsEnum.VP8
                        );

                        if (
                            encoded != null &&
                            encoded.Length > 0
                        )
                        {
                            _peerConnection.SendVideo(
                                (uint)(90000 / targetFps),
                                encoded
                            );
                            framesSent++;
                            ticksSinceSend = 0;
                        }
                    }
                    else
                    {
                        ticksSinceSend++;
                    }
                }
                catch (Exception ex)
                {
                    OnStreamingError?.Invoke(ex.ToString());
                }

                try
                {
                    await Task.Delay(
                        1000 / targetFps,
                        ct
                    );
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, ct);
    }

    public void StopStreamingLoop()
    {
        _captureCts?.Cancel();
        _captureCts?.Dispose();

        _captureCts = null;

        _frameProcessor.Reset();
    }

    public void StopSession()
    {
        StopStreamingLoop();

        lock (_iceLock)
        {
            _remoteDescriptionSet = false;
        }

        _peerConnection?.Close("session_ended");
        _peerConnection?.Dispose();

        _peerConnection = null;

        _vpxEncoder?.Dispose();
        _vpxEncoder = null;
    }

    public void Dispose()
    {
        StopSession();
        _screenCapture.Dispose();
    }
}
