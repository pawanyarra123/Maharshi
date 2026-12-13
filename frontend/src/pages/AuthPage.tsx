import { FormEvent, useState } from "react";
import { useNavigate } from "react-router-dom";
import { api, ApiError } from "../services/api";

interface AuthPageProps {
  onAuthenticated: (token: string, email: string) => void;
}

export function AuthPage({ onAuthenticated }: AuthPageProps) {
  const navigate = useNavigate();
  const [mode, setMode] = useState<"login" | "register">("login");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [fullName, setFullName] = useState("");
  const [deviceIdJump, setDeviceIdJump] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSubmitting(true);
    setError(null);
    try {
      const res =
        mode === "login"
          ? await api.loginUser(email, password)
          : await api.registerUser(email, password, fullName);
      onAuthenticated(res.access_token, res.user.email);
      navigate("/");
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Authentication failed.");
    } finally {
      setSubmitting(false);
    }
  };

  const handleJump = (e: FormEvent) => {
    e.preventDefault();
    const cleaned = deviceIdJump.trim().toUpperCase();
    if (cleaned) {
      navigate(`/connect/${encodeURIComponent(cleaned)}`);
    }
  };

  return (
    <main style={{ maxWidth: 460, margin: "3rem auto", padding: "0 1rem", display: "grid", gap: "1.5rem" }}>
      <div className="card">
        <h1 style={{ marginTop: 0, fontSize: "1.35rem" }}>
          {mode === "login" ? "Owner Sign In" : "Create CloudView Account"}
        </h1>
        <form onSubmit={handleSubmit} style={{ display: "grid", gap: "0.9rem" }}>
          {mode === "register" && (
            <div>
              <label htmlFor="full-name" style={{ display: "block", marginBottom: "0.35rem", fontSize: "0.85rem" }}>
                Full Name
              </label>
              <input
                id="full-name"
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
                placeholder="Optional"
              />
            </div>
          )}
          <div>
            <label htmlFor="email" style={{ display: "block", marginBottom: "0.35rem", fontSize: "0.85rem" }}>
              Email
            </label>
            <input
              id="email"
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              required
            />
          </div>
          <div>
            <label htmlFor="password" style={{ display: "block", marginBottom: "0.35rem", fontSize: "0.85rem" }}>
              Password
            </label>
            <input
              id="password"
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              minLength={8}
              required
            />
          </div>

          {error && <p style={{ margin: 0, color: "#fca5a5", fontSize: "0.9rem" }}>{error}</p>}

          <button type="submit" className="btn-primary" disabled={submitting}>
            {submitting ? "Please wait..." : mode === "login" ? "Sign In" : "Create Account"}
          </button>
        </form>

        <button
          type="button"
          className="btn-secondary"
          style={{ width: "100%", marginTop: "0.75rem" }}
          onClick={() => {
            setMode(mode === "login" ? "register" : "login");
            setError(null);
          }}
        >
          {mode === "login" ? "Need an account? Register" : "Already have an account? Sign In"}
        </button>
      </div>

      <div className="card">
        <h2 style={{ marginTop: 0, fontSize: "1.1rem" }}>Viewer Quick Connect (Laptop B)</h2>
        <form onSubmit={handleJump} style={{ display: "flex", gap: "0.6rem" }}>
          <input
            value={deviceIdJump}
            onChange={(e) => setDeviceIdJump(e.target.value)}
            placeholder="Enter Device ID (e.g. CV-10025)"
            required
          />
          <button type="submit" className="btn-secondary" style={{ whiteSpace: "nowrap" }}>
            Connect
          </button>
        </form>
      </div>
    </main>
  );
}
