import { describe, expect, it } from "vitest";
import { buildViewerWsUrl } from "./api";

describe("api helpers", () => {
  it("builds authenticated viewer WebSocket URL", () => {
    const url = buildViewerWsUrl("sess-123", "tok-abc");
    expect(url).toContain("/ws/viewer/sess-123");
    expect(url).toContain("token=tok-abc");
  });
});
