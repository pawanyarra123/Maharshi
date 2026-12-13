import uuid
from typing import Any

from sqlalchemy.orm import Session

from app.models import AuditLog


def record_audit_event(
    db: Session,
    *,
    event_type: str,
    actor_type: str,
    user_id: uuid.UUID | None = None,
    device_pk: uuid.UUID | None = None,
    session_id: uuid.UUID | None = None,
    ip_address: str | None = None,
    details: dict[str, Any] | None = None,
) -> AuditLog:
    """Create and stage an AuditLog record in the current database session."""
    entry = AuditLog(
        user_id=user_id,
        device_pk=device_pk,
        session_id=session_id,
        event_type=event_type,
        actor_type=actor_type,
        ip_address=ip_address,
        details=details,
    )
    db.add(entry)
    return entry
