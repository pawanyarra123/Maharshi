import { Link } from "react-router-dom";

export function Navbar() {
  return (
    <header
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        padding: "1rem 1.5rem",
        borderBottom: "1px solid var(--border)",
        backgroundColor: "rgba(11, 17, 32, 0.85)",
        backdropFilter: "blur(8px)",
      }}
    >
      <Link
        to="/"
        style={{ display: "flex", alignItems: "center", gap: "0.6rem", color: "var(--text)" }}
      >
        <span
          style={{
            display: "inline-grid",
            placeItems: "center",
            width: 32,
            height: 32,
            borderRadius: 8,
            background: "var(--accent)",
            color: "#082f49",
            fontWeight: 800,
          }}
        >
          CV
        </span>
        <span style={{ fontWeight: 700, fontSize: "1.1rem" }}>CloudView</span>
      </Link>
      <span style={{ color: "var(--text-muted)", fontSize: "0.85rem" }}>Browser Viewer</span>
    </header>
  );
}

