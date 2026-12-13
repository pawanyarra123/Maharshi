from datetime import datetime, timedelta, timezone

from fastapi.testclient import TestClient
from sqlalchemy.orm import Session

from app.models import Device


def _register_and_login(client: TestClient, email: str = "owner@cloudview.io") -> str:
    resp = client.post(
        "/api/v1/auth/register",
        json={
            "email": email,
            "password": "StrongPassword123!",
            "full_name": "Test Owner",
        },
    )
    assert resp.status_code == 201
    return resp.json()["access_token"]


def _register_and_pair_device(
    client: TestClient, user_token: str, access_password: str = "RemotePass99!"
) -> tuple[str, str, str]:
    reg = client.post(
        "/api/v1/devices/register",
        headers={"Authorization": f"Bearer {user_token}"},
        json={
            "name": "Laptop A",
            "os_info": "Windows 11 Pro",
            "access_password": access_password,
            "screen_sharing_enabled": True,
            "cursor_permission_enabled": True,
        },
    )
    assert reg.status_code == 201
    data = reg.json()
    device_id = data["device"]["device_id"]
    device_secret = data["device_secret"]
    assert device_id.startswith("CV-")

    pair = client.post(
        "/api/v1/devices/pair",
        json={"device_id": device_id, "device_secret": device_secret},
    )
    assert pair.status_code == 200
    device_token = pair.json()["device_token"]
    return device_id, device_secret, device_token


def test_user_auth_flow(client: TestClient) -> None:
    token = _register_and_login(client, "alice@cloudview.io")

    dup = client.post(
        "/api/v1/auth/register",
        json={"email": "alice@cloudview.io", "password": "StrongPassword123!"},
    )
    assert dup.status_code == 409

    bad_login = client.post(
        "/api/v1/auth/login",
        json={"email": "alice@cloudview.io", "password": "WrongPassword"},
    )
    assert bad_login.status_code == 401

    good_login = client.post(
        "/api/v1/auth/login",
        json={"email": "alice@cloudview.io", "password": "StrongPassword123!"},
    )
    assert good_login.status_code == 200

    me = client.get("/api/v1/auth/me", headers={"Authorization": f"Bearer {token}"})
    assert me.status_code == 200
    assert me.json()["email"] == "alice@cloudview.io"


def test_device_registration_ownership_and_heartbeat(
    client: TestClient, db_session: Session
) -> None:
    owner_token = _register_and_login(client, "owner1@cloudview.io")
    other_token = _register_and_login(client, "owner2@cloudview.io")

    device_id, _, device_token = _register_and_pair_device(client, owner_token)

    # Other user cannot access owner1's device
    other_get = client.get(
        f"/api/v1/devices/{device_id}",
        headers={"Authorization": f"Bearer {other_token}"},
    )
    assert other_get.status_code == 404

    # Host sends heartbeat with monitor info
    hb = client.post(
        f"/api/v1/devices/{device_id}/heartbeat",
        headers={"Authorization": f"Bearer {device_token}"},
        json={
            "monitors": [{"id": "DISPLAY1", "width": 1920, "height": 1080, "primary": True}],
        },
    )
    assert hb.status_code == 200
    assert hb.json()["is_online"] is True
    assert len(hb.json()["monitors"]) == 1

    # Simulate stale heartbeat -> device becomes effectively offline
    device = db_session.query(Device).filter(Device.device_id == device_id).first()
    assert device is not None
    device.last_heartbeat_at = datetime.now(timezone.utc) - timedelta(minutes=5)
    db_session.commit()

    status_resp = client.get(f"/api/v1/sessions/device/{device_id}/status")
    assert status_resp.status_code == 200
    assert status_resp.json()["is_online"] is False


def test_viewer_session_auth_lockout_and_termination(client: TestClient) -> None:
    owner_token = _register_and_login(client, "host@cloudview.io")
    device_id, _, _ = _register_and_pair_device(client, owner_token, "Secret123!")

    # 5 failed password attempts trigger lockout (429 on 6th attempt)
    for _ in range(5):
        fail = client.post(
            "/api/v1/sessions/authenticate",
            json={"device_id": device_id, "access_password": "WrongPassword"},
        )
        assert fail.status_code == 401

    locked = client.post(
        "/api/v1/sessions/authenticate",
        json={"device_id": device_id, "access_password": "Secret123!"},
    )
    assert locked.status_code == 429

    # Owner changes password -> resets lockout
    pw_change = client.patch(
        f"/api/v1/devices/{device_id}/password",
        headers={"Authorization": f"Bearer {owner_token}"},
        json={"new_access_password": "NewSecret456!"},
    )
    assert pw_change.status_code == 204

    auth_ok = client.post(
        "/api/v1/sessions/authenticate",
        json={"device_id": device_id, "access_password": "NewSecret456!"},
    )
    assert auth_ok.status_code == 201
    session_token = auth_ok.json()["session_token"]
    session_id = auth_ok.json()["session"]["session_id"]

    # Terminate session
    term = client.post(
        f"/api/v1/sessions/{session_id}/terminate",
        headers={"Authorization": f"Bearer {session_token}"},
        json={"reason": "user_clicked_disconnect"},
    )
    assert term.status_code == 200
    assert term.json()["status"] == "ended"


def test_sharing_disabled_and_device_revocation(client: TestClient) -> None:
    owner_token = _register_and_login(client, "revoke@cloudview.io")
    device_id, device_secret, _ = _register_and_pair_device(client, owner_token, "Pass789!")

    # Disable sharing
    upd = client.patch(
        f"/api/v1/devices/{device_id}/settings",
        headers={"Authorization": f"Bearer {owner_token}"},
        json={"screen_sharing_enabled": False},
    )
    assert upd.status_code == 200
    assert upd.json()["screen_sharing_enabled"] is False

    denied = client.post(
        "/api/v1/sessions/authenticate",
        json={"device_id": device_id, "access_password": "Pass789!"},
    )
    assert denied.status_code == 403

    # Revoke device
    rev = client.post(
        f"/api/v1/devices/{device_id}/revoke",
        headers={"Authorization": f"Bearer {owner_token}"},
    )
    assert rev.status_code == 200
    assert rev.json()["is_revoked"] is True

    pair_revoked = client.post(
        "/api/v1/devices/pair",
        json={"device_id": device_id, "device_secret": device_secret},
    )
    assert pair_revoked.status_code == 403


def test_websocket_signaling_relay(client: TestClient) -> None:
    owner_token = _register_and_login(client, "ws@cloudview.io")
    device_id, _, device_token = _register_and_pair_device(client, owner_token, "WsPass123!")

    auth_resp = client.post(
        "/api/v1/sessions/authenticate",
        json={"device_id": device_id, "access_password": "WsPass123!"},
    )
    assert auth_resp.status_code == 201
    session_token = auth_resp.json()["session_token"]
    session_id = auth_resp.json()["session"]["session_id"]

    with client.websocket_connect(f"/api/v1/ws/host/{device_id}?token={device_token}") as host_ws:
        with client.websocket_connect(
            f"/api/v1/ws/viewer/{session_id}?token={session_token}"
        ) as viewer_ws:
            # Host receives automatic session_request notification
            req_msg = host_ws.receive_json()
            assert req_msg["type"] == "session_request"
            assert req_msg["session_id"] == session_id

            # Viewer sends WebRTC offer -> relayed to host
            viewer_ws.send_json({"type": "offer", "sdp": "v=0-mock-offer"})
            relayed_offer = host_ws.receive_json()
            assert relayed_offer["type"] == "offer"
            assert relayed_offer["sdp"] == "v=0-mock-offer"
            assert relayed_offer["session_id"] == session_id

            # Host sends WebRTC answer -> relayed to viewer
            host_ws.send_json(
                {"type": "answer", "session_id": session_id, "sdp": "v=0-mock-answer"}
            )
            relayed_answer = viewer_ws.receive_json()
            assert relayed_answer["type"] == "answer"
            assert relayed_answer["sdp"] == "v=0-mock-answer"
