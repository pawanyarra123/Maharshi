import logging
from typing import Any

from fastapi import WebSocket

logger = logging.getLogger("cloudview.signaling")

ALLOWED_SIGNAL_TYPES = {
    "offer",
    "answer",
    "ice_candidate",
    "monitor_select",
    "session_ready",
    "ping",
    "pong",
}


class SignalingManager:
    """Manages active WebSocket connections for host devices and viewer sessions."""

    def __init__(self) -> None:
        self._hosts: dict[str, WebSocket] = {}
        self._viewers: dict[str, WebSocket] = {}
        self._session_device: dict[str, str] = {}

    async def connect_host(self, device_id: str, websocket: WebSocket) -> None:
        await websocket.accept()
        self._hosts[device_id] = websocket
        logger.info("Host %s connected to signaling", device_id)

    def disconnect_host(self, device_id: str) -> None:
        self._hosts.pop(device_id, None)
        logger.info("Host %s disconnected from signaling", device_id)

    async def connect_viewer(
        self, session_id: str, device_id: str, websocket: WebSocket
    ) -> None:
        await websocket.accept()
        self._viewers[session_id] = websocket
        self._session_device[session_id] = device_id
        logger.info("Viewer session %s connected for device %s", session_id, device_id)

    def disconnect_viewer(self, session_id: str) -> None:
        self._viewers.pop(session_id, None)
        self._session_device.pop(session_id, None)
        logger.info("Viewer session %s disconnected from signaling", session_id)

    def is_host_connected(self, device_id: str) -> bool:
        return device_id in self._hosts

    async def send_to_host(self, device_id: str, message: dict[str, Any]) -> bool:
        ws = self._hosts.get(device_id)
        if not ws:
            return False
        await ws.send_json(message)
        return True

    async def send_to_viewer(self, session_id: str, message: dict[str, Any]) -> bool:
        ws = self._viewers.get(session_id)
        if not ws:
            return False
        await ws.send_json(message)
        return True

    async def notify_session_terminated(
        self, session_id: str, device_id: str, reason: str
    ) -> None:
        payload = {"type": "session_terminated", "session_id": session_id, "reason": reason}
        await self.send_to_viewer(session_id, payload)
        await self.send_to_host(device_id, payload)


signaling_manager = SignalingManager()
