import uuid
from datetime import datetime, timezone

from sqlalchemy import Boolean, DateTime, ForeignKey, String, Uuid
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.database import Base


def utcnow() -> datetime:
    return datetime.now(timezone.utc)


class RemoteSession(Base):
    """Authorized remote viewing session between Laptop B and Laptop A."""

    __tablename__ = "remote_sessions"

    id: Mapped[uuid.UUID] = mapped_column(Uuid(as_uuid=True), primary_key=True, default=uuid.uuid4)
    session_token_jti: Mapped[str] = mapped_column(String(64), unique=True, index=True, nullable=False)
    device_pk: Mapped[uuid.UUID] = mapped_column(
        Uuid(as_uuid=True), ForeignKey("devices.id", ondelete="CASCADE"), index=True, nullable=False
    )
    status: Mapped[str] = mapped_column(String(32), default="pending", nullable=False)
    viewer_ip: Mapped[str | None] = mapped_column(String(64), nullable=True)
    viewer_user_agent: Mapped[str | None] = mapped_column(String(512), nullable=True)
    selected_monitor_id: Mapped[str | None] = mapped_column(String(64), nullable=True)
    cursor_enabled: Mapped[bool] = mapped_column(Boolean, default=True, nullable=False)
    started_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=utcnow, nullable=False)
    expires_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False)
    ended_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)
    end_reason: Mapped[str | None] = mapped_column(String(128), nullable=True)

    device = relationship("Device", back_populates="sessions")
