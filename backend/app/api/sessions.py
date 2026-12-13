import uuid
from typing import Any

from fastapi import APIRouter, Depends, HTTPException, Request, status
from pydantic import BaseModel, Field
from sqlalchemy.orm import Session

from app.config import Settings, get_settings
from app.database import get_db
from app.models import RemoteSession
from app.security.permissions import get_current_viewer_session
from app.services.session_service import (
    authenticate_viewer_session,
    get_device_public_status,
    terminate_session,
)

router = APIRouter(prefix="/sessions", tags=["sessions"])


class DevicePublicStatusResponse(BaseModel):
    exists: bool
    device_id: str
    name: str | None = None
    is_online: bool
    screen_sharing_enabled: bool
    cursor_permission_enabled: bool
    monitors: list[dict[str, Any]] = []


class AuthenticateSessionRequest(BaseModel):
    device_id: str = Field(..., min_length=3, max_length=32)
    access_password: str = Field(..., min_length=1, max_length=128)


class SessionResponse(BaseModel):
    session_id: str
    device_id: str
    status: str
    cursor_enabled: bool
    expires_at: str


class AuthenticateSessionResponse(BaseModel):
    session_token: str
    token_type: str = "bearer"
    session: SessionResponse
    monitors: list[dict[str, Any]] = []


class TerminateSessionRequest(BaseModel):
    reason: str = Field(default="viewer_disconnected", max_length=128)


@router.get(
    "/device/{device_id}/status",
    response_model=DevicePublicStatusResponse,
    summary="Check whether a device is online and sharing is enabled",
)
def device_status(
    device_id: str,
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> DevicePublicStatusResponse:
    return DevicePublicStatusResponse(**get_device_public_status(db, settings, device_id))


@router.post(
    "/authenticate",
    response_model=AuthenticateSessionResponse,
    status_code=status.HTTP_201_CREATED,
    summary="Authenticate Laptop B viewer with device access password",
)
def authenticate(
    body: AuthenticateSessionRequest,
    request: Request,
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> AuthenticateSessionResponse:
    ip = request.client.host if request.client else None
    ua = request.headers.get("User-Agent")
    session, device, token = authenticate_viewer_session(
        db,
        settings,
        device_id=body.device_id,
        access_password=body.access_password,
        viewer_ip=ip,
        viewer_user_agent=ua,
    )
    return AuthenticateSessionResponse(
        session_token=token,
        session=SessionResponse(
            session_id=str(session.id),
            device_id=device.device_id,
            status=session.status,
            cursor_enabled=session.cursor_enabled,
            expires_at=session.expires_at.isoformat(),
        ),
        monitors=device.monitors_json or [],
    )


@router.get(
    "/current",
    response_model=SessionResponse,
    summary="Get current authenticated viewer session info",
)
def current_session(
    session: RemoteSession = Depends(get_current_viewer_session),
) -> SessionResponse:
    return SessionResponse(
        session_id=str(session.id),
        device_id=session.device.device_id,
        status=session.status,
        cursor_enabled=session.cursor_enabled,
        expires_at=session.expires_at.isoformat(),
    )


@router.post(
    "/{session_id}/terminate",
    response_model=SessionResponse,
    summary="Terminate an active remote session",
)
def terminate(
    session_id: str,
    body: TerminateSessionRequest,
    request: Request,
    current_session: RemoteSession = Depends(get_current_viewer_session),
    db: Session = Depends(get_db),
) -> SessionResponse:
    try:
        target_id = uuid.UUID(session_id)
    except ValueError as exc:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Invalid session ID.",
        ) from exc

    if current_session.id != target_id:
        raise HTTPException(
            status_code=status.HTTP_403_FORBIDDEN,
            detail="Cannot terminate another session.",
        )

    ip = request.client.host if request.client else None
    ended = terminate_session(
        db,
        session=current_session,
        reason=body.reason,
        actor_type="viewer",
        ip_address=ip,
    )
    return SessionResponse(
        session_id=str(ended.id),
        device_id=ended.device.device_id,
        status=ended.status,
        cursor_enabled=ended.cursor_enabled,
        expires_at=ended.expires_at.isoformat(),
    )
