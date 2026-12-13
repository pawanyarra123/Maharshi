import { describe, expect, it, vi } from "vitest";
import {
  blockRestrictedEvent,
  createRateLimitedCursorSender,
  normalizePointerCoordinates,
} from "./inputPolicy";

describe("inputPolicy", () => {
  it("normalizes and clamps pointer coordinates to [0, 1]", () => {
    const bounds = { left: 100, top: 50, width: 1000, height: 500 };

    expect(normalizePointerCoordinates(600, 300, bounds)).toEqual({ x: 0.5, y: 0.5 });
    expect(normalizePointerCoordinates(0, 0, bounds)).toEqual({ x: 0, y: 0 });
    expect(normalizePointerCoordinates(2000, 1000, bounds)).toEqual({ x: 1, y: 1 });
    expect(normalizePointerCoordinates(100, 50, { left: 0, top: 0, width: 0, height: 100 })).toBeNull();
  });

  it("rate-limits cursor_move messages and emits movement-only payload", () => {
    const sendFn = vi.fn();
    const sender = createRateLimitedCursorSender(sendFn, 20);
    const bounds = { left: 0, top: 0, width: 100, height: 100 };

    expect(sender(50, 25, bounds, "DISPLAY1", 1000)).toBe(true);
    expect(sender(60, 30, bounds, "DISPLAY1", 1010)).toBe(false);
    expect(sender(75, 50, bounds, "DISPLAY1", 1025)).toBe(true);

    expect(sendFn).toHaveBeenCalledTimes(2);
    expect(sendFn).toHaveBeenNthCalledWith(1, {
      type: "cursor_move",
      x: 0.5,
      y: 0.25,
      monitor_id: "DISPLAY1",
    });
  });

  it("blocks restricted events by preventing default and stopping propagation", () => {
    const preventDefault = vi.fn();
    const stopPropagation = vi.fn();
    const result = blockRestrictedEvent({ preventDefault, stopPropagation });

    expect(result).toBe(false);
    expect(preventDefault).toHaveBeenCalledOnce();
    expect(stopPropagation).toHaveBeenCalledOnce();
  });
});
