
import {
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";

import { buildViewerWsUrl } from "../services/api";
import { CursorMoveMessage } from "../security/inputPolicy";

export type ConnectionState =
  | "idle"
  | "connecting"
  | "connected"
  | "reconnecting"
  | "disconnected"
  | "error";

interface UseWebRtcViewerOptions {
  sessionId: string;
  sessionToken: string;
  onSessionTerminated?: (reason: string) => void;
}

const DEFAULT_ICE_SERVERS: RTCIceServer[] = [
  { urls: "stun:stun.l.google.com:19302" },
  { urls: "stun:stun1.l.google.com:19302" },
];

export function useWebRtcViewer({
  sessionId,
  sessionToken,
  onSessionTerminated,
}: UseWebRtcViewerOptions) {
  const [connectionState, setConnectionState] =
    useState<ConnectionState>("connecting");

  const [latencyMs, setLatencyMs] =
    useState<number | null>(null);

  const [errorMessage, setErrorMessage] =
    useState<string | null>(null);

  const [remoteStream, setRemoteStream] =
    useState<MediaStream | null>(null);

  const wsRef = useRef<WebSocket | null>(null);
  const pcRef = useRef<RTCPeerConnection | null>(null);
  const dataChannelRef = useRef<RTCDataChannel | null>(null);

  const onSessionTerminatedRef = useRef(onSessionTerminated);

  useEffect(() => {
    onSessionTerminatedRef.current = onSessionTerminated;
  }, [onSessionTerminated]);

  const cleanup = useCallback(() => {
    if (dataChannelRef.current) {
      dataChannelRef.current.close();
      dataChannelRef.current = null;
    }

    if (pcRef.current) {
      pcRef.current.close();
      pcRef.current = null;
    }

    if (wsRef.current) {
      wsRef.current.close();
      wsRef.current = null;
    }

    setRemoteStream(null);
  }, []);

  const sendCursorMove = useCallback(
    (msg: CursorMoveMessage) => {
      const dc = dataChannelRef.current;

      if (dc?.readyState === "open") {
        dc.send(JSON.stringify(msg));
      }
    },
    []
  );

  const selectMonitor = useCallback(
    (monitorId: string) => {
      const ws = wsRef.current;

      if (ws?.readyState === WebSocket.OPEN) {
        ws.send(
          JSON.stringify({
            type: "monitor_select",
            session_id: sessionId,
            monitor_id: monitorId,
          })
        );
      }
    },
    [sessionId]
  );

  useEffect(() => {
    let disposed = false;
    let remoteDescriptionSet = false;

    const pendingIceCandidates: RTCIceCandidateInit[] = [];

    setConnectionState("connecting");
    setErrorMessage(null);
    setRemoteStream(null);

    console.log("[WebRTC] Starting viewer:", sessionId);

    const pc = new RTCPeerConnection({
      iceServers: DEFAULT_ICE_SERVERS,
    });

    pcRef.current = pc;

    const remoteMediaStream = new MediaStream();

    const dc = pc.createDataChannel(
      "cursor-control",
      {
        ordered: false,
        maxRetransmits: 0,
      }
    );

    dataChannelRef.current = dc;

    dc.onopen = () => {
      console.log("[WebRTC] Cursor data channel opened.");
    };

    dc.onerror = (event) => {
      console.error("[WebRTC] Data channel error:", event);
    };

    pc.addTransceiver("video", {
      direction: "recvonly",
    });

    pc.ontrack = (event) => {
      if (disposed) return;

      console.log("[WebRTC] Remote video track received.");

      const stream = event.streams[0];

      if (stream) {
        setRemoteStream(stream);
      } else {
        remoteMediaStream.addTrack(event.track);
        setRemoteStream(remoteMediaStream);
      }
    };

    pc.onconnectionstatechange = () => {
      if (disposed) return;

      console.log(
        "[WebRTC] Connection state:",
        pc.connectionState
      );

      switch (pc.connectionState) {
        case "connected":
          setConnectionState("connected");
          setErrorMessage(null);
          break;

        case "disconnected":
          setConnectionState("reconnecting");
          break;

        case "failed":
          setConnectionState("error");
          setErrorMessage("WebRTC connection failed.");
          break;

        case "closed":
          setConnectionState("disconnected");
          break;
      }
    };

    pc.oniceconnectionstatechange = () => {
      console.log(
        "[WebRTC] ICE state:",
        pc.iceConnectionState
      );
    };

    pc.onsignalingstatechange = () => {
      console.log(
        "[WebRTC] Signaling state:",
        pc.signalingState
      );
    };

    pc.onicecandidate = (event) => {
      if (
        disposed ||
        !event.candidate ||
        wsRef.current?.readyState !== WebSocket.OPEN
      ) {
        return;
      }

      console.log("[WebRTC] Sending ICE candidate.");

      wsRef.current.send(
        JSON.stringify({
          type: "ice_candidate",
          session_id: sessionId,
          candidate: event.candidate.toJSON(),
        })
      );
    };

    const ws = new WebSocket(
      buildViewerWsUrl(sessionId, sessionToken)
    );

    wsRef.current = ws;

    ws.onopen = async () => {
      if (disposed) {
        ws.close();
        return;
      }

      console.log("[WebRTC] Signaling WebSocket opened.");

      try {
        const offer = await pc.createOffer();

        await pc.setLocalDescription(offer);

        if (disposed || ws.readyState !== WebSocket.OPEN) {
          return;
        }

        ws.send(
          JSON.stringify({
            type: "offer",
            session_id: sessionId,
            sdp: pc.localDescription?.sdp,
          })
        );

        console.log("[WebRTC] Offer sent to host.");
      } catch (err) {
        console.error("[WebRTC] Offer creation failed:", err);

        setConnectionState("error");

        setErrorMessage(
          err instanceof Error
            ? err.message
            : "Failed to create WebRTC offer."
        );
      }
    };

    ws.onmessage = async (event) => {
      if (disposed) return;

      try {
        const msg = JSON.parse(event.data);

        console.log(
          "[WebRTC] Signaling message received:",
          msg.type,
          msg
        );

        if (msg.type === "answer" && msg.sdp) {
          await pc.setRemoteDescription({
            type: "answer",
            sdp: msg.sdp,
          });

          remoteDescriptionSet = true;

          console.log("[WebRTC] Remote answer applied.");

          for (const candidate of pendingIceCandidates) {
            await pc.addIceCandidate(candidate);
          }

          pendingIceCandidates.length = 0;
        }

        else if (msg.type === "ice_candidate" && msg.candidate) {
          if (remoteDescriptionSet) {
            await pc.addIceCandidate(msg.candidate);
          } else {
            pendingIceCandidates.push(msg.candidate);

            console.log(
              "[WebRTC] Remote ICE candidate queued."
            );
          }
        }

        else if (msg.type === "error") {
          console.error(
            "[WebRTC] Backend signaling error:",
            msg.detail
          );

          setConnectionState("error");
          setErrorMessage(msg.detail || "Signaling error.");
        }

        else if (msg.type === "session_terminated") {
          setConnectionState("disconnected");

          onSessionTerminatedRef.current?.(
            msg.reason || "Session ended"
          );

          cleanup();
        }

      } catch (err) {
        console.error(
          "[WebRTC] Failed to process signaling message:",
          err
        );
      }
    };

    ws.onerror = (event) => {
      if (disposed) return;

      console.error("[WebRTC] WebSocket error:", event);

      setConnectionState("error");
      setErrorMessage("Signaling WebSocket connection error.");
    };

    ws.onclose = (event) => {
      if (disposed) return;

      console.error(
        "[WebRTC] WebSocket closed:",
        event.code,
        event.reason
      );

      setConnectionState((prev) =>
        prev === "error" ? prev : "disconnected"
      );
    };

    const statsInterval = window.setInterval(async () => {
      if (
        disposed ||
        pc.connectionState !== "connected"
      ) {
        return;
      }

      try {
        const stats = await pc.getStats();

        stats.forEach((report) => {
          if (
            report.type === "candidate-pair" &&
            report.state === "succeeded" &&
            typeof report.currentRoundTripTime === "number"
          ) {
            setLatencyMs(
              Math.round(
                report.currentRoundTripTime * 1000
              )
            );
          }
        });
      } catch (err) {
        console.warn("[WebRTC] Stats error:", err);
      }
    }, 2000);

    return () => {
      disposed = true;

      window.clearInterval(statsInterval);

      ws.close();
      dc.close();
      pc.close();

      if (wsRef.current === ws) {
        wsRef.current = null;
      }

      if (pcRef.current === pc) {
        pcRef.current = null;
      }

      if (dataChannelRef.current === dc) {
        dataChannelRef.current = null;
      }
    };
  }, [
    sessionId,
    sessionToken,
    cleanup,
  ]);

  return {
    connectionState,
    latencyMs,
    errorMessage,
    remoteStream,
    sendCursorMove,
    selectMonitor,
    disconnect: cleanup,
  };
}
