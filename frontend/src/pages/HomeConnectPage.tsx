import { FormEvent, useState } from "react";
import { useNavigate } from "react-router-dom";

export function HomeConnectPage() {
  const navigate = useNavigate();
  const [deviceId, setDeviceId] = useState("");

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    const cleaned = deviceId.trim().toUpperCase();
    if (cleaned) {
      navigate(`/connect/${encodeURIComponent(cleaned)}`);
    }
  };

  return (
    <main style={{ maxWidth: 440, margin: "5rem auto", padding: "0 1rem" }}>
      <div className="card">
        <h1 style={{ marginTop: 0, fontSize: "1.45rem" }}>Connect to CloudView</h1>
        <p style={{ color: "var(--text-muted)", fontSize: "0.92rem", marginTop: 0 }}>
          Enter the Device ID shown in the CloudView app on Laptop A.
        </p>

        <form onSubmit={handleSubmit} style={{ display: "grid", gap: "1rem" }}>
          <div>
            <label
              htmlFor="device-id-input"
              style={{ display: "block", marginBottom: "0.4rem", fontSize: "0.85rem" }}
            >
              Device ID
            </label>
            <input
              id="device-id-input"
              value={deviceId}
              onChange={(e) => setDeviceId(e.target.value)}
              placeholder="e.g. CV-10025"
              required
              autoFocus
            />
          </div>

          <button type="submit" className="btn-primary">
            Continue
          </button>
        </form>
      </div>
    </main>
  );
}
