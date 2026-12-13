
import uuid
import logging

from fastapi import (
    APIRouter,
    Depends,
    Query,
    WebSocket,
    WebSocketDisconnect,
    status,
)
from sqlalchemy.orm import Session

from app.config import Settings, get_settings
from app.database import get_db
from app.models import Device, RemoteSession
from app.security.jwt import TokenError, decode_jwt
from app.services.device_service import record_heartbeat
from app.services.signaling_service import (
    ALLOWED_SIGNAL_TYPES,
    signaling_manager,
)

logger = logging.getLogger("cloudview.ws")

router = APIRouter(prefix="/ws", tags=["signaling"])


@router.websocket("/host/{device_id}")
async def host_signaling_ws(
    websocket: WebSocket,
    device_id: str,
    token: str = Query(...),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> None:

    # Authenticate host
    try:
        payload = decode_jwt(
            token,
            settings.secret_key,
            expected_type="device",
        )

        if payload.get("sub") != device_id:
            await websocket.close(
                code=status.WS_1008_POLICY_VIOLATION
            )
            return

    except TokenError:
        await websocket.close(
            code=status.WS_1008_POLICY_VIOLATION
        )
        return

    device = (
        db.query(Device)
        .filter(Device.device_id == device_id)
        .first()
    )

    if not device or device.is_revoked:
        await websocket.close(
            code=status.WS_1008_POLICY_VIOLATION
        )
        return

    await signaling_manager.connect_host(device_id, websocket)

    logger.info("Host connected: %s", device_id)

    try:
        record_heartbeat(db, device=device)

        while True:
            data = await websocket.receive_json()

            if not isinstance(data, dict):
                await websocket.send_json({
                    "type": "error",
                    "detail": "Invalid message format.",
                })
                continue

            msg_type = data.get("type")

            # Heartbeat
            if msg_type == "heartbeat":

                record_heartbeat(
                    db,
                    device=device,
                    monitors=data.get("monitors"),
                    os_info=data.get("os_info"),
                )

                await websocket.send_json({
                    "type": "heartbeat_ack",
                    "screen_sharing_enabled": device.screen_sharing_enabled,
                    "cursor_permission_enabled": device.cursor_permission_enabled,
                    "is_revoked": device.is_revoked,
                })

                continue

            # Validate message
            if msg_type not in ALLOWED_SIGNAL_TYPES:
                await websocket.send_json({
                    "type": "error",
                    "detail": f"Unsupported signal type: {msg_type}",
                })
                continue

            target_session_id = data.get("session_id")

            if not target_session_id:
                logger.warning(
                    "Host message missing session_id: %s",
                    msg_type,
                )
                continue

            sent = await signaling_manager.send_to_viewer(
                target_session_id,
                {
                    **data,
                    "from": "host",
                    "device_id": device_id,
                },
            )

            logger.info(
                "Host -> Viewer | type=%s | session=%s | delivered=%s",
                msg_type,
                target_session_id,
                sent,
            )

            if not sent:
                logger.warning(
                    "Viewer unavailable for session %s",
                    target_session_id,
                )

    except WebSocketDisconnect:
        logger.info("Host disconnected: %s", device_id)

    except Exception:
        logger.exception("Host WebSocket error: %s", device_id)

    finally:
        signaling_manager.disconnect_host(device_id)


@router.websocket("/viewer/{session_id}")
async def viewer_signaling_ws(
    websocket: WebSocket,
    session_id: str,
    token: str = Query(...),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> None:

    # Authenticate viewer
    try:
        payload = decode_jwt(
            token,
            settings.secret_key,
            expected_type="session",
        )

        if payload.get("sub") != session_id:
            await websocket.close(
                code=status.WS_1008_POLICY_VIOLATION
            )
            return

        parsed_session_id = uuid.UUID(session_id)

    except (TokenError, ValueError):
        await websocket.close(
            code=status.WS_1008_POLICY_VIOLATION
        )
        return

    session = db.get(RemoteSession, parsed_session_id)

    if not session or session.status not in ("pending", "active"):
        await websocket.close(
            code=status.WS_1008_POLICY_VIOLATION
        )
        return

    device = session.device

    if (
        not device
        or device.is_revoked
        or not device.screen_sharing_enabled
    ):
        await websocket.close(
            code=status.WS_1008_POLICY_VIOLATION
        )
        return

    session.status = "active"
    db.commit()

    await signaling_manager.connect_viewer(
        session_id,
        device.device_id,
        websocket,
    )

    logger.info(
        "Viewer connected: session=%s device=%s",
        session_id,
        device.device_id,
    )

    try:
        # Notify Windows host
        host_sent = await signaling_manager.send_to_host(
            device.device_id,
            {
                "type": "session_request",
                "session_id": session_id,
                "cursor_enabled": session.cursor_enabled,
            },
        )

        logger.info(
            "Session request sent to host: session=%s delivered=%s",
            session_id,
            host_sent,
        )

        if not host_sent:
            await websocket.send_json({
                "type": "error",
                "detail": "Windows host is not connected to signaling server.",
            })

            await websocket.close(
                code=status.WS_1011_INTERNAL_ERROR
            )
            return

        # Receive viewer signaling messages
        while True:
            data = await websocket.receive_json()

            if not isinstance(data, dict):
                await websocket.send_json({
                    "type": "error",
                    "detail": "Invalid message format.",
                })
                continue

            msg_type = data.get("type")

            if msg_type not in ALLOWED_SIGNAL_TYPES:
                await websocket.send_json({
                    "type": "error",
                    "detail": f"Unsupported signal type: {msg_type}",
                })
                continue

            sent = await signaling_manager.send_to_host(
                device.device_id,
                {
                    **data,
                    "from": "viewer",
                    "session_id": session_id,
                },
            )

            logger.info(
                "Viewer -> Host | type=%s | session=%s | delivered=%s",
                msg_type,
                session_id,
                sent,
            )

            if not sent:
                await websocket.send_json({
                    "type": "error",
                    "detail": "Failed to deliver signaling message to Windows host.",
                })

    except WebSocketDisconnect:
        logger.info(
            "Viewer disconnected: %s",
            session_id,
        )

    except Exception:
        logger.exception(
            "Viewer WebSocket error: %s",
            session_id,
        )

    finally:
        signaling_manager.disconnect_viewer(session_id)

        await signaling_manager.send_to_host(
            device.device_id,
            {
                "type": "viewer_disconnected",
                "session_id": session_id,
            },
        )
