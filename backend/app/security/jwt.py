import base64
import hashlib
import hmac
import json
import time
import uuid
from typing import Any


class TokenError(ValueError):
    """Raised when a JWT is malformed, expired, or has an invalid signature."""


def _b64url_encode(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def _b64url_decode(segment: str) -> bytes:
    padding = "=" * (-len(segment) % 4)
    return base64.urlsafe_b64decode((segment + padding).encode("ascii"))


def create_jwt(
    subject: str,
    secret_key: str,
    expires_minutes: int,
    token_type: str,
    extra_claims: dict[str, Any] | None = None,
) -> tuple[str, str]:
    """Create an HS256 JWT and return (token, jti)."""
    now = int(time.time())
    jti = uuid.uuid4().hex
    header = {"alg": "HS256", "typ": "JWT"}
    payload: dict[str, Any] = {
        "sub": subject,
        "type": token_type,
        "jti": jti,
        "iat": now,
        "exp": now + expires_minutes * 60,
    }
    if extra_claims:
        payload.update(extra_claims)

    header_b64 = _b64url_encode(json.dumps(header, separators=(",", ":")).encode("utf-8"))
    payload_b64 = _b64url_encode(json.dumps(payload, separators=(",", ":")).encode("utf-8"))
    signing_input = f"{header_b64}.{payload_b64}".encode("ascii")
    signature = hmac.new(secret_key.encode("utf-8"), signing_input, hashlib.sha256).digest()
    token = f"{header_b64}.{payload_b64}.{_b64url_encode(signature)}"
    return token, jti


def decode_jwt(
    token: str,
    secret_key: str,
    expected_type: str | None = None,
) -> dict[str, Any]:
    """Verify and decode an HS256 JWT."""
    parts = token.split(".")
    if len(parts) != 3:
        raise TokenError("Malformed token.")

    header_b64, payload_b64, sig_b64 = parts
    signing_input = f"{header_b64}.{payload_b64}".encode("ascii")
    expected_sig = hmac.new(secret_key.encode("utf-8"), signing_input, hashlib.sha256).digest()

    try:
        actual_sig = _b64url_decode(sig_b64)
        payload = json.loads(_b64url_decode(payload_b64).decode("utf-8"))
    except Exception as exc:
        raise TokenError("Invalid token encoding.") from exc

    if not hmac.compare_digest(actual_sig, expected_sig):
        raise TokenError("Invalid token signature.")

    exp = payload.get("exp")
    if not isinstance(exp, (int, float)) or int(time.time()) >= exp:
        raise TokenError("Token has expired.")

    if expected_type and payload.get("type") != expected_type:
        raise TokenError("Unexpected token type.")

    return payload
