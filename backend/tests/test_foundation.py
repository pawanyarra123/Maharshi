from datetime import datetime, timedelta, timezone

import pytest
from fastapi.testclient import TestClient
from sqlalchemy.orm import Session

from app.config import Settings
from app.database import check_db_connection
from app.models import AuditLog, Device, DeviceCredential, RemoteSession, User


def test_settings_normalizes_postgres_urls() -> None:
    """Railway/Heroku postgres:// and postgresql:// URLs normalize to psycopg v3."""
    s1 = Settings(database_url="postgres://user:pass@localhost:5432/cloudview")
    s2 = Settings(database_url="postgresql://user:pass@localhost:5432/cloudview")
    assert s1.database_url == "postgresql+psycopg://user:pass@localhost:5432/cloudview"
    assert s2.database_url == "postgresql+psycopg://user:pass@localhost:5432/cloudview"
    assert s1.is_sqlite is False


def test_settings_rejects_insecure_production_defaults() -> None:
    """Production environment must reject default secret key and debug=True."""
    with pytest.raises(ValueError, match="SECRET_KEY"):
        Settings(app_env="production")

    with pytest.raises(ValueError, match="DEBUG"):
        Settings(app_env="production", secret_key="strong-prod-secret", debug=True)


def test_root_and_health_endpoints(client: TestClient) -> None:
    """Root and /health endpoints respond with expected metadata and headers."""
    root_resp = client.get("/")
    assert root_resp.status_code == 200
    assert root_resp.json()["service"] == "CloudView Backend"
    assert "X-Request-ID" in root_resp.headers
    assert "X-Process-Time-Ms" in root_resp.headers

    health_resp = client.get("/health")
    assert health_resp.status_code == 200
    payload = health_resp.json()
    assert payload["status"] == "ok"
    assert payload["database"] == "connected"
    assert payload["environment"] == "test"


def test_database_connectivity(db_session: Session) -> None:
    """check_db_connection succeeds against an active SQLAlchemy session."""
    assert check_db_connection(db_session) is True


def test_core_models_crud_and_relationships(db_session: Session) -> None:
    """User, Device, DeviceCredential, RemoteSession, and AuditLog persist cleanly."""
    user = User(
        email="owner@example.com",
        password_hash="hashed-owner-password",
        full_name="Laptop A Owner",
    )
    db_session.add(user)
    db_session.flush()

    device = Device(
        device_id="CV-10025",
        owner_id=user.id,
        name="Laptop A",
        os_info="Windows 11 Pro",
        is_online=True,
        monitors_json=[{"id": "DISPLAY1", "width": 1920, "height": 1080, "primary": True}],
    )
    db_session.add(device)
    db_session.flush()

    credential = DeviceCredential(
        device_pk=device.id,
        access_password_hash="hashed-access-password",
        device_secret_hash="hashed-device-secret",
    )
    db_session.add(credential)

    now = datetime.now(timezone.utc)
    session = RemoteSession(
        session_token_jti="jti-test-001",
        device_pk=device.id,
        status="active",
        viewer_ip="203.0.113.10",
        selected_monitor_id="DISPLAY1",
        cursor_enabled=True,
        started_at=now,
        expires_at=now + timedelta(minutes=15),
    )
    db_session.add(session)
    db_session.flush()

    audit = AuditLog(
        user_id=user.id,
        device_pk=device.id,
        session_id=session.id,
        event_type="session.started",
        actor_type="viewer",
        ip_address="203.0.113.10",
        details={"monitor": "DISPLAY1"},
    )
    db_session.add(audit)
    db_session.commit()

    db_session.refresh(user)
    db_session.refresh(device)

    assert len(user.devices) == 1
    assert user.devices[0].device_id == "CV-10025"
    assert device.credential is not None
    assert device.credential.access_password_hash == "hashed-access-password"
    assert len(device.sessions) == 1
    assert device.sessions[0].session_token_jti == "jti-test-001"
