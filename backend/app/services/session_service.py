import uuid
from datetime import datetime, timedelta, timezone

from fastapi import HTTPException, status
from sqlalchemy.orm import Session

from app.config import Settings
from app.models import Device, RemoteSession
from app.security.jwt import create_jwt
from app.security.password import verify_secret
from app.services.audit_service import record_audit_event
from app.services.device_service import is_device_effectively_online

_MAX_FAILED_ATTEMPTS = 5
_LOCKOUT_MINUTES = 5


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


def _ensure_aware(dt: datetime) -> datetime:
    if dt.tzinfo is None:
        return dt.replace(tzinfo=timezone.utc)
    return dt


def get_device_public_status(
    db: Session,
    settings: Settings,
    device_id: str,
) -> dict:
    """Return non-sensitive availability status for Laptop B pre-flight checks."""
    device = db.query(Device).filter(Device.device_id == device_id).first()
    if not device or device.is_revoked:
        return {
            "exists": False,
            "device_id": device_id,
            "is_online": False,
            "screen_sharing_enabled": False,
            "cursor_permission_enabled": False,
            "monitors": [],
        }

    return {
        "exists": True,
        "device_id": device.device_id,
        "name": device.name,
        "is_online": is_device_effectively_online(device, settings.heartbeat_timeout_seconds),
        "screen_sharing_enabled": device.screen_sharing_enabled,
        "cursor_permission_enabled": device.cursor_permission_enabled,
        "monitors": device.monitors_json or [],
    }


def authenticate_viewer_session(
    db: Session,
    settings: Settings,
    *,
    device_id: str,
    access_password: str,
    viewer_ip: str | None = None,
    viewer_user_agent: str | None = None,
) -> tuple[RemoteSession, Device, str]:
    """Verify device access password and create a short-lived authorized remote session."""
    device = db.query(Device).filter(Device.device_id == device_id).first()
    if not device or not device.credential or device.is_revoked:
        raise HTTPException(
            status_code=status.HTTP_404_NOT_FOUND,
            detail="Device not found or unavailable.",
        )

    if not is_device_effectively_online(device, settings.heartbeat_timeout_seconds):
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="Host device is currently offline.",
        )

    if not device.screen_sharing_enabled:
        raise HTTPException(
            status_code=status.HTTP_403_FORBIDDEN,
            detail="Screen sharing is disabled on the host device.",
        )

    cred = device.credential
    now = _utcnow()
    if cred.locked_until and now < _ensure_aware(cred.locked_until):
        raise HTTPException(
            status_code=status.HTTP_429_TOO_MANY_REQUESTS,
            detail="Too many failed password attempts. Please try again later.",
        )

    if not verify_secret(access_password, cred.access_password_hash):
        cred.failed_attempts += 1
        event = "session.auth_failed"
        if cred.failed_attempts >= _MAX_FAILED_ATTEMPTS:
            cred.locked_until = now + timedelta(minutes=_LOCKOUT_MINUTES)
            event = "session.auth_locked"

        record_audit_event(
            db,
            event_type=event,
            actor_type="viewer",
            device_pk=device.id,
            ip_address=viewer_ip,
            details={"failed_attempts": cred.failed_attempts},
        )
        db.commit()
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid device access password.",
        )

    # Reset lockout counters on successful authentication
    cred.failed_attempts = 0
    cred.locked_until = None

    jti = uuid.uuid4().hex
    expires_at = now + timedelta(minutes=settings.session_token_expire_minutes)

    session = RemoteSession(
        session_token_jti=jti,
        device_pk=device.id,
        status="pending",
        viewer_ip=viewer_ip,
        viewer_user_agent=viewer_user_agent[:512] if viewer_user_agent else None,
        cursor_enabled=device.cursor_permission_enabled,
        started_at=now,
        expires_at=expires_at,
    )
    db.add(session)
    db.flush()

    token, _ = create_jwt(
        subject=str(session.id),
        secret_key=settings.secret_key,
        expires_minutes=settings.session_token_expire_minutes,
        token_type="session",
        extra_claims={"device_id": device.device_id, "jti": jti},
    )

    record_audit_event(
        db,
        event_type="session.created",
        actor_type="viewer",
        user_id=device.owner_id,
        device_pk=device.id,
        session_id=session.id,
        ip_address=viewer_ip,
    )
    db.commit()
    db.refresh(session)
    return session, device, token


def terminate_session(
    db: Session,
    *,
    session: RemoteSession,
    reason: str = "viewer_disconnected",
    actor_type: str = "viewer",
    ip_address: str | None = None,
) -> RemoteSession:
    """Terminate an active or pending remote session."""
    if session.status in ("pending", "active"):
        session.status = "ended"
        session.ended_at = _utcnow()
        session.end_reason = reason
        record_audit_event(
            db,
            event_type="session.terminated",
            actor_type=actor_type,
            device_pk=session.device_pk,
            session_id=session.id,
            ip_address=ip_address,
            details={"reason": reason},
        )
        db.commit()
        db.refresh(session)
    return session
