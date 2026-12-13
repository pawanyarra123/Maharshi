import { useEffect, useMemo, useRef, useState } from "react";
import { useWebRtcViewer } from "../hooks/useWebRtcViewer";
import { blockRestrictedEvent, createRateLimitedCursorSender } from "../security/inputPolicy";
import { api, MonitorInfo, SessionInfo } from "../services/api";

interface RemoteViewerProps {
  session: SessionInfo;
  sessionToken: string;
  monitors: MonitorInfo[];
  onDisconnected: (reason?: string) => void;
}

export function RemoteViewer({
  session,
  sessionToken,
  monitors,
  onDisconnected,
}: RemoteViewerProps) {
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const [selectedMonitor, setSelectedMonitor] = useState<string>(
    monitors.find((m) => m.primary)?.id ?? monitors[0]?.id ?? "PRIMARY"
  );

  const {
    connectionState,
    latencyMs,
    errorMessage,
    remoteStream,
    sendCursorMove,
    selectMonitor,
    disconnect,
  } = useWebRtcViewer({
    sessionId: session.session_id,
    sessionToken,
    onSessionTerminated: (reason) => onDisconnected(reason),
  });

  const throttledCursorSend = useMemo(
    () => createRateLimitedCursorSender(sendCursorMove, 16),
    [sendCursorMove]
  );

  useEffect(() => {
    if (videoRef.current && remoteStream) {
      videoRef.current.srcObject = remoteStream;
    }
  }, [remoteStream]);

  const handleMonitorChange = (monitorId: string) => {
    setSelectedMonitor(monitorId);
    selectMonitor(monitorId);
  };

  const handleMouseMove = (e: React.MouseEvent<HTMLDivElement>) => {
    if (!session.cursor_enabled || !videoRef.current) return;
    const rect = videoRef.current.getBoundingClientRect();
    throttledCursorSend(e.clientX, e.clientY, rect, selectedMonitor);
  };

  const handleDisconnect = async () => {
    disconnect();
    try {
      await api.terminateSession(sessionToken, session.session_id, "viewer_clicked_disconnect");
    } catch {
      // Session may already be closed
    }
    onDisconnected("Disconnected by viewer");
  };

  const statusBadgeClass =
    connectionState === "connected"
      ? "badge badge-online"
      : connectionState === "error" || connectionState === "disconnected"
        ? "badge badge-danger"
        : "badge badge-offline";

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "1rem", padding: "1rem 1.5rem" }}>
      <div
        className="card"
        style={{
          display: "flex",
          flexWrap: "wrap",
          alignItems: "center",
          justifyContent: "space-between",
          gap: "1rem",
          padding: "0.85rem 1.25rem",
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: "0.85rem", flexWrap: "wrap" }}>
          <strong>{session.device_id}</strong>
          <span className={statusBadgeClass}>{connectionState}</span>
          <span style={{ color: "var(--text-muted)", fontSize: "0.85rem" }}>
            Latency: {latencyMs !== null ? `${latencyMs} ms` : "measuring..."}
          </span>
          <span style={{ color: "var(--text-muted)", fontSize: "0.85rem" }}>
            Input: {session.cursor_enabled ? "Cursor movement only" : "View only"}
          </span>
        </div>

        <div style={{ display: "flex", alignItems: "center", gap: "0.75rem" }}>
          <select
            aria-label="Monitor selection"
            value={selectedMonitor}
            onChange={(e) => handleMonitorChange(e.target.value)}
            style={{ width: "auto", minWidth: 180 }}
          >
            <option value="PRIMARY">Primary Monitor</option>
            {monitors.map((m) => (
              <option key={m.id} value={m.id}>
                {m.name || m.id} ({m.width}x{m.height})
              </option>
            ))}
            {monitors.length > 1 && <option value="COMBINED">Combined Monitor View</option>}
          </select>

          <button type="button" className="btn-danger" onClick={handleDisconnect}>
            Disconnect
          </button>
        </div>
      </div>

      {errorMessage && (
        <div className="card" style={{ borderColor: "var(--danger)", color: "#fca5a5" }}>
          {errorMessage}
        </div>
      )}

      {/* Restricted surface: only mousemove is forwarded; clicks, wheel, keyboard, clipboard, and drops are blocked */}
      <div
        role="region"
        aria-label="Remote Desktop Stream"
        tabIndex={0}
        onMouseMove={handleMouseMove}
        onMouseDown={blockRestrictedEvent}
        onMouseUp={blockRestrictedEvent}
        onClick={blockRestrictedEvent}
        onDoubleClick={blockRestrictedEvent}
        onContextMenu={blockRestrictedEvent}
        onWheel={blockRestrictedEvent}
        onKeyDown={blockRestrictedEvent}
        onKeyUp={blockRestrictedEvent}
        onPaste={blockRestrictedEvent}
        onCopy={blockRestrictedEvent}
        onCut={blockRestrictedEvent}
        onDrop={blockRestrictedEvent}
        onDragOver={blockRestrictedEvent}
        style={{
          position: "relative",
          backgroundColor: "#020617",
          border: "1px solid var(--border)",
          borderRadius: 12,
          overflow: "hidden",
          minHeight: "70vh",
          display: "grid",
          placeItems: "center",
          userSelect: "none",
          outline: "none",
        }}
      >
        <video
          ref={videoRef}
          autoPlay
          playsInline
          muted
          style={{
            width: "100%",
            maxHeight: "78vh",
            objectFit: "contain",
            pointerEvents: "none",
          }}
        />
        {!remoteStream && (
          <div style={{ position: "absolute", color: "var(--text-muted)", textAlign: "center" }}>
            <p style={{ margin: 0, fontWeight: 600 }}>Waiting for host video stream...</p>
            <p style={{ margin: "0.35rem 0 0", fontSize: "0.85rem" }}>
              WebRTC negotiation in progress ({connectionState})
            </p>
          </div>
        )}
      </div>
    </div>
  );
}
