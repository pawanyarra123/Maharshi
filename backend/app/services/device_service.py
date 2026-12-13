import secrets
from datetime import datetime, timedelta, timezone
from typing import Any

from fastapi import HTTPException, status
from sqlalchemy.orm import Session

from app.config import Settings
from app.models import Device, DeviceCredential, RemoteSession, User
from app.security.jwt import create_jwt
from app.security.password import hash_secret, verify_secret
from app.services.audit_service import record_audit_event


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


def _ensure_aware(dt: datetime) -> datetime:
    """Ensure SQLite naive datetimes are treated as UTC."""
    if dt.tzinfo is None:
        return dt.replace(tzinfo=timezone.utc)
    return dt


def generate_unique_device_id(db: Session) -> str:
    """Generate a unique human-readable Device ID such as CV-10482."""
    for _ in range(25):
        candidate = f"CV-{secrets.randbelow(90000) + 10000}"
        if not db.query(Device.id).filter(Device.device_id == candidate).first():
            return candidate
    raise RuntimeError("Unable to allocate a unique Device ID.")


def is_device_effectively_online(device: Device, timeout_seconds: int) -> bool:
    """Return True only if the device is marked online, not revoked, and has a fresh heartbeat."""
    if device.is_revoked or not device.is_online or device.last_heartbeat_at is None:
        return False
    age = _utcnow() - _ensure_aware(device.last_heartbeat_at)
    return age <= timedelta(seconds=timeout_seconds)


def register_device(
    db: Session,
    *,
    owner: User,
    name: str,
    access_password: str,
    os_info: str | None = None,
    screen_sharing_enabled: bool = True,
    cursor_permission_enabled: bool = True,
    ip_address: str | None = None,
) -> tuple[Device, str]:
    """Register a new Laptop A device and return (device, one_time_device_secret)."""
    device_id = generate_unique_device_id(db)
    device_secret = secrets.token_urlsafe(32)

    device = Device(
        device_id=device_id,
        owner_id=owner.id,
        name=name.strip(),
        os_info=os_info.strip() if os_info else None,
        is_online=False,
        screen_sharing_enabled=screen_sharing_enabled,
        cursor_permission_enabled=cursor_permission_enabled,
        is_revoked=False,
    )
    db.add(device)
    db.flush()

    credential = DeviceCredential(
        device_pk=device.id,
        access_password_hash=hash_secret(access_password),
        device_secret_hash=hash_secret(device_secret),
    )
    db.add(credential)

    record_audit_event(
        db,
        event_type="device.registered",
        actor_type="user",
        user_id=owner.id,
        device_pk=device.id,
        ip_address=ip_address,
        details={"device_id": device_id, "name": device.name},
    )
    db.commit()
    db.refresh(device)
    return device, device_secret


def get_owned_device(db: Session, *, owner: User, device_id: str) -> Device:
    """Fetch a device by public device_id and verify ownership."""
    device = db.query(Device).filter(Device.device_id == device_id).first()
    if not device or device.owner_id != owner.id:
        raise HTTPException(
            status_code=status.HTTP_404_NOT_FOUND,
            detail="Device not found.",
        )
    return device


def list_user_devices(db: Session, *, owner: User) -> list[Device]:
    """Return all devices owned by the given user."""
    return (
        db.query(Device)
        .filter(Device.owner_id == owner.id)
        .order_by(Device.created_at.desc())
        .all()
    )


def pair_device(
    db: Session,
    settings: Settings,
    *,
    device_id: str,
    device_secret: str,
    ip_address: str | None = None,
) -> tuple[Device, str]:
    """Authenticate a Laptop A host agent and issue a paired device JWT."""
    device = db.query(Device).filter(Device.device_id == device_id).first()
    if not device or not device.credential:
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid device credentials.",
        )

    if device.is_revoked:
        raise HTTPException(
            status_code=status.HTTP_403_FORBIDDEN,
            detail="Device has been revoked.",
        )

    if not verify_secret(device_secret, device.credential.device_secret_hash):
        record_audit_event(
            db,
            event_type="device.pair_failed",
            actor_type="host",
            device_pk=device.id,
            ip_address=ip_address,
        )
        db.commit()
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid device credentials.",
        )

    device.is_online = True
    device.last_heartbeat_at = _utcnow()

    record_audit_event(
        db,
        event_type="device.paired",
        actor_type="host",
        user_id=device.owner_id,
        device_pk=device.id,
        ip_address=ip_address,
    )
    db.commit()
    db.refresh(device)

    token, _ = create_jwt(
        subject=device.device_id,
        secret_key=settings.secret_key,
        expires_minutes=settings.access_token_expire_minutes,
        token_type="device",
        extra_claims={"owner_id": str(device.owner_id)},
    )
    return device, token


def record_heartbeat(
    db: Session,
    *,
    device: Device,
    monitors: list[dict[str, Any]] | None = None,
    os_info: str | None = None,
) -> Device:
    """Update device online status, heartbeat timestamp, and monitor metadata."""
    device.is_online = True
    device.last_heartbeat_at = _utcnow()
    if monitors is not None:
        device.monitors_json = monitors
    if os_info is not None:
        device.os_info = os_info
    db.commit()
    db.refresh(device)
    return device


def update_device_settings(
    db: Session,
    *,
    device: Device,
    name: str | None = None,
    screen_sharing_enabled: bool | None = None,
    cursor_permission_enabled: bool | None = None,
    ip_address: str | None = None,
) -> Device:
    """Update routine host settings and terminate active sessions if sharing is disabled."""
    if name is not None:
        device.name = name.strip()
    if cursor_permission_enabled is not None:
        device.cursor_permission_enabled = cursor_permission_enabled

    sharing_disabled = False
    if screen_sharing_enabled is not None:
        if device.screen_sharing_enabled and not screen_sharing_enabled:
            sharing_disabled = True
        device.screen_sharing_enabled = screen_sharing_enabled

    if sharing_disabled:
        now = _utcnow()
        active_sessions = (
            db.query(RemoteSession)
            .filter(
                RemoteSession.device_pk == device.id,
                RemoteSession.status.in_(["pending", "active"]),
            )
            .all()
        )
        for sess in active_sessions:
            sess.status = "ended"
            sess.ended_at = now
            sess.end_reason = "host_sharing_disabled"

    record_audit_event(
        db,
        event_type="device.settings_updated",
        actor_type="user",
        user_id=device.owner_id,
        device_pk=device.id,
        ip_address=ip_address,
        details={
            "screen_sharing_enabled": device.screen_sharing_enabled,
            "cursor_permission_enabled": device.cursor_permission_enabled,
        },
    )
    db.commit()
    db.refresh(device)
    return device


def change_device_password(
    db: Session,
    *,
    device: Device,
    new_access_password: str,
    ip_address: str | None = None,
) -> None:
    """Update the remote-access password hash for a device."""
    if not device.credential:
        raise HTTPException(
            status_code=status.HTTP_400_BAD_REQUEST,
            detail="Device credentials not initialized.",
        )

    device.credential.access_password_hash = hash_secret(new_access_password)
    device.credential.failed_attempts = 0
    device.credential.locked_until = None
    device.credential.password_updated_at = _utcnow()

    record_audit_event(
        db,
        event_type="device.password_changed",
        actor_type="user",
        user_id=device.owner_id,
        device_pk=device.id,
        ip_address=ip_address,
    )
    db.commit()


def revoke_device(
    db: Session,
    *,
    device: Device,
    ip_address: str | None = None,
) -> Device:
    """Permanently revoke a device and terminate any active remote sessions."""
    now = _utcnow()
    device.is_revoked = True
    device.is_online = False
    device.screen_sharing_enabled = False

    active_sessions = (
        db.query(RemoteSession)
        .filter(
            RemoteSession.device_pk == device.id,
            RemoteSession.status.in_(["pending", "active"]),
        )
        .all()
    )
    for sess in active_sessions:
        sess.status = "revoked"
        sess.ended_at = now
        sess.end_reason = "device_revoked"

    record_audit_event(
        db,
        event_type="device.revoked",
        actor_type="user",
        user_id=device.owner_id,
        device_pk=device.id,
        ip_address=ip_address,
    )
    db.commit()
    db.refresh(device)
    return device
