export interface CursorMoveMessage {
  type: "cursor_move";
  x: number;
  y: number;
  monitor_id: string;
}

export interface RectBounds {
  left: number;
  top: number;
  width: number;
  height: number;
}

/**
 * Clamp and normalize pointer coordinates to [0, 1] relative to the video surface.
 */
export function normalizePointerCoordinates(
  clientX: number,
  clientY: number,
  bounds: RectBounds
): { x: number; y: number } | null {
  if (bounds.width <= 0 || bounds.height <= 0) {
    return null;
  }
  const rawX = (clientX - bounds.left) / bounds.width;
  const rawY = (clientY - bounds.top) / bounds.height;
  const x = Math.min(1, Math.max(0, Number(rawX.toFixed(4))));
  const y = Math.min(1, Math.max(0, Number(rawY.toFixed(4))));
  return { x, y };
}

/**
 * Rate-limited sender that only emits movement-only cursor messages.
 */
export function createRateLimitedCursorSender(
  sendFn: (msg: CursorMoveMessage) => void,
  minIntervalMs = 16
) {
  let lastSentAt = 0;

  return (
    clientX: number,
    clientY: number,
    bounds: RectBounds,
    monitorId: string,
    now = Date.now()
  ): boolean => {
    if (now - lastSentAt < minIntervalMs) {
      return false;
    }
    const coords = normalizePointerCoordinates(clientX, clientY, bounds);
    if (!coords) {
      return false;
    }
    lastSentAt = now;
    sendFn({
      type: "cursor_move",
      x: coords.x,
      y: coords.y,
      monitor_id: monitorId,
    });
    return true;
  };
}

/**
 * Strictly block clicks, scrolling, keyboard shortcuts, clipboard, and file drops
 * on the remote viewer surface.
 */
export function blockRestrictedEvent(event: {
  preventDefault: () => void;
  stopPropagation: () => void;
}): false {
  event.preventDefault();
  event.stopPropagation();
  return false;
}
