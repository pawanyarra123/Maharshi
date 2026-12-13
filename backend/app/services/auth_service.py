from fastapi import HTTPException, status
from sqlalchemy.orm import Session

from app.config import Settings
from app.models import User
from app.security.jwt import create_jwt
from app.security.password import hash_secret, verify_secret
from app.services.audit_service import record_audit_event


def register_user(
    db: Session,
    settings: Settings,
    *,
    email: str,
    password: str,
    full_name: str | None = None,
    ip_address: str | None = None,
) -> tuple[User, str]:
    """Register a new CloudView account owner and return (user, access_token)."""
    normalized_email = email.strip().lower()
    existing = db.query(User).filter(User.email == normalized_email).first()
    if existing:
        raise HTTPException(
            status_code=status.HTTP_409_CONFLICT,
            detail="An account with this email already exists.",
        )

    user = User(
        email=normalized_email,
        password_hash=hash_secret(password),
        full_name=full_name.strip() if full_name else None,
        is_active=True,
    )
    db.add(user)
    db.flush()

    record_audit_event(
        db,
        event_type="user.registered",
        actor_type="user",
        user_id=user.id,
        ip_address=ip_address,
        details={"email": normalized_email},
    )
    db.commit()
    db.refresh(user)

    token, _ = create_jwt(
        subject=str(user.id),
        secret_key=settings.secret_key,
        expires_minutes=settings.access_token_expire_minutes,
        token_type="user",
    )
    return user, token


def authenticate_user(
    db: Session,
    settings: Settings,
    *,
    email: str,
    password: str,
    ip_address: str | None = None,
) -> tuple[User, str]:
    """Verify user credentials and issue a short-lived access JWT."""
    normalized_email = email.strip().lower()
    user = db.query(User).filter(User.email == normalized_email).first()

    if not user or not verify_secret(password, user.password_hash):
        record_audit_event(
            db,
            event_type="user.login_failed",
            actor_type="user",
            user_id=user.id if user else None,
            ip_address=ip_address,
            details={"email": normalized_email},
        )
        db.commit()
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid email or password.",
        )

    if not user.is_active:
        raise HTTPException(
            status_code=status.HTTP_403_FORBIDDEN,
            detail="User account is disabled.",
        )

    record_audit_event(
        db,
        event_type="user.login",
        actor_type="user",
        user_id=user.id,
        ip_address=ip_address,
    )
    db.commit()

    token, _ = create_jwt(
        subject=str(user.id),
        secret_key=settings.secret_key,
        expires_minutes=settings.access_token_expire_minutes,
        token_type="user",
    )
    return user, token
