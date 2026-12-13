import { FormEvent, useCallback, useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { api, ApiError, DeviceInfo } from "../services/api";

interface DeviceDashboardProps {
  token: string;
}

export function DeviceDashboard({ token }: DeviceDashboardProps) {
  const [devices, setDevices] = useState<DeviceInfo[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [newName, setNewName] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [createdSecret, setCreatedSecret] = useState<{ deviceId: string; secret: string } | null>(
    null
  );

  const loadDevices = useCallback(async () => {
    setLoading(true);
    try {
      const list = await api.listDevices(token);
      setDevices(list);
      setError(null);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Failed to load devices.");
    } finally {
      setLoading(false);
    }
  }, [token]);

  useEffect(() => {
    loadDevices();
  }, [loadDevices]);

  const handleRegister = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      const res = await api.registerDevice(token, {
        name: newName,
        access_password: newPassword,
        os_info: "Windows",
      });
      setCreatedSecret({ deviceId: res.device.device_id, secret: res.device_secret });
      setNewName("");
      setNewPassword("");
      await loadDevices();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Failed to register device.");
    }
  };

  const toggleSetting = async (
    device: DeviceInfo,
    field: "screen_sharing_enabled" | "cursor_permission_enabled"
  ) => {
    try {
      await api.updateDeviceSettings(token, device.device_id, {
        [field]: !device[field],
      });
      await loadDevices();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Failed to update setting.");
    }
  };

  const handleRevoke = async (deviceId: string) => {
    try {
      await api.revokeDevice(token, deviceId);
      await loadDevices();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Failed to revoke device.");
    }
  };

  return (
    <main style={{ maxWidth: 960, margin: "2rem auto", padding: "0 1rem", display: "grid", gap: "1.5rem" }}>
      <section className="card">
        <h2 style={{ marginTop: 0, fontSize: "1.2rem" }}>Register New Host (Laptop A)</h2>
        <form
          onSubmit={handleRegister}
          style={{ display: "grid", gridTemplateColumns: "1fr 1fr auto", gap: "0.75rem", alignItems: "end" }}
        >
          <div>
            <label htmlFor="device-name" style={{ display: "block", marginBottom: "0.35rem", fontSize: "0.85rem" }}>
              Device Name
            </label>
            <input
              id="device-name"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
              placeholder="e.g. Office Laptop A"
              required
            />
          </div>
          <div>
            <label htmlFor="device-pass" style={{ display: "block", marginBottom: "0.35rem", fontSize: "0.85rem" }}>
              Remote Access Password
            </label>
            <input
              id="device-pass"
              type="password"
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
              placeholder="Min 6 characters"
              minLength={6}
              required
            />
          </div>
          <button type="submit" className="btn-primary">
            Register Device
          </button>
        </form>

        {createdSecret && (
          <div
            style={{
              marginTop: "1rem",
              padding: "0.85rem",
              borderRadius: 8,
              backgroundColor: "rgba(56, 189, 248, 0.1)",
              border: "1px solid var(--accent)",
            }}
          >
            <strong>Host Provisioned ({createdSecret.deviceId})</strong> — Save this one-time device
            secret for the Windows Host Agent:
            <code style={{ display: "block", marginTop: "0.4rem", wordBreak: "break-all" }}>
              {createdSecret.secret}
            </code>
          </div>
        )}
      </section>

      {error && (
        <div className="card" style={{ borderColor: "var(--danger)", color: "#fca5a5" }}>
          {error}
        </div>
      )}

      <section className="card">
        <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "1rem" }}>
          <h2 style={{ margin: 0, fontSize: "1.2rem" }}>Registered Devices</h2>
          <button type="button" className="btn-secondary" onClick={loadDevices}>
            Refresh
          </button>
        </div>

        {loading ? (
          <p style={{ color: "var(--text-muted)" }}>Loading devices...</p>
        ) : devices.length === 0 ? (
          <p style={{ color: "var(--text-muted)" }}>No devices registered yet.</p>
        ) : (
          <div style={{ display: "grid", gap: "0.85rem" }}>
            {devices.map((d) => (
              <div
                key={d.device_id}
                style={{
                  display: "flex",
                  flexWrap: "wrap",
                  justifyContent: "space-between",
                  alignItems: "center",
                  gap: "1rem",
                  padding: "1rem",
                  borderRadius: 10,
                  border: "1px solid var(--border)",
                  backgroundColor: "var(--bg)",
                }}
              >
                <div>
                  <div style={{ display: "flex", alignItems: "center", gap: "0.6rem" }}>
                    <strong>{d.name}</strong>
                    <code style={{ color: "var(--accent)" }}>{d.device_id}</code>
                    {d.is_revoked ? (
                      <span className="badge badge-danger">Revoked</span>
                    ) : (
                      <span className={d.is_online ? "badge badge-online" : "badge badge-offline"}>
                        {d.is_online ? "Online" : "Offline"}
                      </span>
                    )}
                  </div>
                  <div style={{ color: "var(--text-muted)", fontSize: "0.85rem", marginTop: "0.3rem" }}>
                    Share URL: <Link to={`/connect/${d.device_id}`}>/connect/{d.device_id}</Link>
                  </div>
                </div>

                {!d.is_revoked && (
                  <div style={{ display: "flex", gap: "0.5rem", flexWrap: "wrap" }}>
                    <button
                      type="button"
                      className="btn-secondary"
                      onClick={() => toggleSetting(d, "screen_sharing_enabled")}
                    >
                      Sharing: {d.screen_sharing_enabled ? "ON" : "OFF"}
                    </button>
                    <button
                      type="button"
                      className="btn-secondary"
                      onClick={() => toggleSetting(d, "cursor_permission_enabled")}
                    >
                      Cursor: {d.cursor_permission_enabled ? "ON" : "OFF"}
                    </button>
                    <button
                      type="button"
                      className="btn-danger"
                      onClick={() => handleRevoke(d.device_id)}
                    >
                      Revoke
                    </button>
                  </div>
                )}
              </div>
            ))}
          </div>
        )}
      </section>
    </main>
  );
}
