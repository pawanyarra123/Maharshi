import { FormEvent, useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import { api, ApiError, DevicePublicStatus, MonitorInfo, SessionInfo } from "../services/api";
import { RemoteViewer } from "../viewer/RemoteViewer";

export function ConnectPage() {
  const { deviceId = "" } = useParams();
  const [statusInfo, setStatusInfo] = useState<DevicePublicStatus | null>(null);
  const [loadingStatus, setLoadingStatus] = useState(true);
  const [password, setPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [activeSession, setActiveSession] = useState<{
    session: SessionInfo;
    token: string;
    monitors: MonitorInfo[];
  } | null>(null);

  useEffect(() => {
    let cancelled = false;
    setLoadingStatus(true);
    setError(null);

    api
      .getDevicePublicStatus(deviceId)
      .then((data) => {
        if (!cancelled) setStatusInfo(data);
      })
      .catch((err) => {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : "Failed to check device status.");
        }
      })
      .finally(() => {
        if (!cancelled) setLoadingStatus(false);
      });

    return () => {
      cancelled = true;
    };
  }, [deviceId]);

  const handleConnect = async (e: FormEvent) => {
    e.preventDefault();
    setSubmitting(true);
    setError(null);
    try {
      const res = await api.authenticateSession(deviceId, password);
      setPassword("");
      setActiveSession({
        session: res.session,
        token: res.session_token,
        monitors: res.monitors,
      });
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Authentication failed.");
    } finally {
      setSubmitting(false);
    }
  };

  if (activeSession) {
    return (
      <RemoteViewer
        session={activeSession.session}
        sessionToken={activeSession.token}
        monitors={activeSession.monitors}
        onDisconnected={(reason) => {
          setActiveSession(null);
          if (reason) setError(reason);
        }}
      />
    );
  }

  return (
    <main style={{ maxWidth: 460, margin: "4rem auto", padding: "0 1rem" }}>
      <div className="card">
        <h1 style={{ marginTop: 0, fontSize: "1.4rem" }}>Connect to {deviceId}</h1>

        {loadingStatus ? (
          <p style={{ color: "var(--text-muted)" }}>Checking host availability...</p>
        ) : !statusInfo?.exists ? (
          <p style={{ color: "#fca5a5" }}>Device {deviceId} was not found or has been revoked.</p>
        ) : (
          <>
            <div style={{ display: "flex", gap: "0.5rem", marginBottom: "1rem", flexWrap: "wrap" }}>
              <span className={statusInfo.is_online ? "badge badge-online" : "badge badge-offline"}>
                {statusInfo.is_online ? "Host Online" : "Host Offline"}
              </span>
              <span
                className={
                  statusInfo.screen_sharing_enabled ? "badge badge-online" : "badge badge-danger"
                }
              >
                {statusInfo.screen_sharing_enabled ? "Sharing Enabled" : "Sharing Disabled"}
              </span>
            </div>

            {!statusInfo.is_online || !statusInfo.screen_sharing_enabled ? (
              <p style={{ color: "var(--text-muted)" }}>
                This computer is not currently accepting remote viewing connections.
              </p>
            ) : (
              <form onSubmit={handleConnect} style={{ display: "grid", gap: "1rem" }}>
                <div>
                  <label
                    htmlFor="access-password"
                    style={{ display: "block", marginBottom: "0.4rem", fontSize: "0.9rem" }}
                  >
                    Remote Access Password
                  </label>
                  <input
                    id="access-password"
                    type="password"
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    placeholder="Enter device access password"
                    required
                    autoFocus
                  />
                </div>

                {error && <p style={{ margin: 0, color: "#fca5a5", fontSize: "0.9rem" }}>{error}</p>}

                <button type="submit" className="btn-primary" disabled={submitting}>
                  {submitting ? "Connecting..." : "View Remote Desktop"}
                </button>
              </form>
            )}
          </>
        )}
      </div>
    </main>
  );
}
