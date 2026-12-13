export interface MonitorInfo {
  id: string;
  name?: string;
  width: number;
  height: number;
  primary?: boolean;
}

export interface UserProfile {
  id: string;
  email: string;
  full_name: string | null;
  is_active: boolean;
}

export interface AuthTokenResponse {
  access_token: string;
  token_type: string;
  user: UserProfile;
}

export interface DeviceInfo {
  device_id: string;
  name: string;
  os_info: string | null;
  is_online: boolean;
  screen_sharing_enabled: boolean;
  cursor_permission_enabled: boolean;
  is_revoked: boolean;
  monitors: MonitorInfo[] | null;
}

export interface RegisterDeviceResponse {
  device: DeviceInfo;
  device_secret: string;
}

export interface DevicePublicStatus {
  exists: boolean;
  device_id: string;
  name: string | null;
  is_online: boolean;
  screen_sharing_enabled: boolean;
  cursor_permission_enabled: boolean;
  monitors: MonitorInfo[];
}

export interface SessionInfo {
  session_id: string;
  device_id: string;
  status: string;
  cursor_enabled: boolean;
  expires_at: string;
}

export interface AuthenticateSessionResponse {
  session_token: string;
  token_type: string;
  session: SessionInfo;
  monitors: MonitorInfo[];
}

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? "/api/v1";

export class ApiError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

async function requestJson<T>(
  path: string,
  options: RequestInit = {},
  token?: string
): Promise<T> {
  const headers = new Headers(options.headers);
  headers.set("Content-Type", "application/json");
  if (token) {
    headers.set("Authorization", `Bearer ${token}`);
  }

  const res = await fetch(`${API_BASE}${path}`, {
    ...options,
    headers,
  });

  if (res.status === 204) {
    return undefined as T;
  }

  const body = await res.json().catch(() => ({}));
  if (!res.ok) {
    const detail = typeof body.detail === "string" ? body.detail : `Request failed (${res.status})`;
    throw new ApiError(res.status, detail);
  }
  return body as T;
}

export const api = {
  registerUser(email: string, password: string, fullName?: string) {
    return requestJson<AuthTokenResponse>("/auth/register", {
      method: "POST",
      body: JSON.stringify({ email, password, full_name: fullName || null }),
    });
  },

  loginUser(email: string, password: string) {
    return requestJson<AuthTokenResponse>("/auth/login", {
      method: "POST",
      body: JSON.stringify({ email, password }),
    });
  },

  getMe(token: string) {
    return requestJson<UserProfile>("/auth/me", {}, token);
  },

  listDevices(token: string) {
    return requestJson<DeviceInfo[]>("/devices", {}, token);
  },

  registerDevice(
    token: string,
    payload: {
      name: string;
      access_password: string;
      os_info?: string;
      screen_sharing_enabled?: boolean;
      cursor_permission_enabled?: boolean;
    }
  ) {
    return requestJson<RegisterDeviceResponse>(
      "/devices/register",
      {
        method: "POST",
        body: JSON.stringify(payload),
      },
      token
    );
  },

  updateDeviceSettings(
    token: string,
    deviceId: string,
    payload: {
      name?: string;
      screen_sharing_enabled?: boolean;
      cursor_permission_enabled?: boolean;
    }
  ) {
    return requestJson<DeviceInfo>(
      `/devices/${encodeURIComponent(deviceId)}/settings`,
      {
        method: "PATCH",
        body: JSON.stringify(payload),
      },
      token
    );
  },

  changeDevicePassword(token: string, deviceId: string, newAccessPassword: string) {
    return requestJson<void>(
      `/devices/${encodeURIComponent(deviceId)}/password`,
      {
        method: "PATCH",
        body: JSON.stringify({ new_access_password: newAccessPassword }),
      },
      token
    );
  },

  revokeDevice(token: string, deviceId: string) {
    return requestJson<DeviceInfo>(
      `/devices/${encodeURIComponent(deviceId)}/revoke`,
      { method: "POST" },
      token
    );
  },

  getDevicePublicStatus(deviceId: string) {
    return requestJson<DevicePublicStatus>(
      `/sessions/device/${encodeURIComponent(deviceId)}/status`
    );
  },

  authenticateSession(deviceId: string, accessPassword: string) {
    return requestJson<AuthenticateSessionResponse>("/sessions/authenticate", {
      method: "POST",
      body: JSON.stringify({
        device_id: deviceId,
        access_password: accessPassword,
      }),
    });
  },

  terminateSession(sessionToken: string, sessionId: string, reason = "viewer_disconnected") {
    return requestJson<SessionInfo>(
      `/sessions/${encodeURIComponent(sessionId)}/terminate`,
      {
        method: "POST",
        body: JSON.stringify({ reason }),
      },
      sessionToken
    );
  },
};

export function buildViewerWsUrl(sessionId: string, sessionToken: string): string {
  const configured = import.meta.env.VITE_WS_BASE_URL as string | undefined;
  if (configured) {
    return `${configured.replace(/\/$/, "")}/ws/viewer/${encodeURIComponent(sessionId)}?token=${encodeURIComponent(sessionToken)}`;
  }
  const protocol = window.location.protocol === "https:" ? "wss:" : "ws:";
  return `${protocol}//${window.location.host}/api/v1/ws/viewer/${encodeURIComponent(sessionId)}?token=${encodeURIComponent(sessionToken)}`;
}
