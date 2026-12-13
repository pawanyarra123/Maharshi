from typing import Any

from fastapi import APIRouter, Depends, HTTPException, Request, status
from pydantic import BaseModel, Field
from sqlalchemy.orm import Session

from app.config import Settings, get_settings
from app.database import get_db
from app.models import Device, User
from app.security.permissions import get_current_device, get_current_user
from app.services.device_service import (
    change_device_password,
    get_owned_device,
    is_device_effectively_online,
    list_user_devices,
    pair_device,
    record_heartbeat,
    register_device,
    revoke_device,
    update_device_settings,
)

router = APIRouter(prefix="/devices", tags=["devices"])


class RegisterDeviceRequest(BaseModel):
    name: str = Field(..., min_length=1, max_length=128)
    access_password: str = Field(..., min_length=6, max_length=128)
    os_info: str | None = Field(default=None, max_length=255)
    screen_sharing_enabled: bool = True
    cursor_permission_enabled: bool = True


class DeviceResponse(BaseModel):
    device_id: str
    name: str
    os_info: str | None
    is_online: bool
    screen_sharing_enabled: bool
    cursor_permission_enabled: bool
    is_revoked: bool
    monitors: list[dict[str, Any]] | None


class RegisterDeviceResponse(BaseModel):
    device: DeviceResponse
    device_secret: str


class PairDeviceRequest(BaseModel):
    device_id: str = Field(..., min_length=3, max_length=32)
    device_secret: str = Field(..., min_length=10, max_length=256)


class PairDeviceResponse(BaseModel):
    device_token: str
    token_type: str = "bearer"
    device: DeviceResponse


class HeartbeatRequest(BaseModel):
    monitors: list[dict[str, Any]] | None = None
    os_info: str | None = Field(default=None, max_length=255)


class UpdateDeviceSettingsRequest(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=128)
    screen_sharing_enabled: bool | None = None
    cursor_permission_enabled: bool | None = None


class ChangePasswordRequest(BaseModel):
    new_access_password: str = Field(..., min_length=6, max_length=128)


def _to_device_response(device: Device, settings: Settings) -> DeviceResponse:
    return DeviceResponse(
        device_id=device.device_id,
        name=device.name,
        os_info=device.os_info,
        is_online=is_device_effectively_online(device, settings.heartbeat_timeout_seconds),
        screen_sharing_enabled=device.screen_sharing_enabled,
        cursor_permission_enabled=device.cursor_permission_enabled,
        is_revoked=device.is_revoked,
        monitors=device.monitors_json,
    )


@router.post(
    "/register",
    response_model=RegisterDeviceResponse,
    status_code=status.HTTP_201_CREATED,
    summary="Register a new Windows host device",
)
def register(
    body: RegisterDeviceRequest,
    request: Request,
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> RegisterDeviceResponse:
    ip = request.client.host if request.client else None
    device, device_secret = register_device(
        db,
        owner=current_user,
        name=body.name,
        access_password=body.access_password,
        os_info=body.os_info,
        screen_sharing_enabled=body.screen_sharing_enabled,
        cursor_permission_enabled=body.cursor_permission_enabled,
        ip_address=ip,
    )
    return RegisterDeviceResponse(
        device=_to_device_response(device, settings),
        device_secret=device_secret,
    )


@router.get("", response_model=list[DeviceResponse], summary="List owned devices")
def list_devices(
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> list[DeviceResponse]:
    devices = list_user_devices(db, owner=current_user)
    return [_to_device_response(d, settings) for d in devices]


@router.get("/{device_id}", response_model=DeviceResponse, summary="Get device details")
def get_device(
    device_id: str,
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> DeviceResponse:
    device = get_owned_device(db, owner=current_user, device_id=device_id)
    return _to_device_response(device, settings)


@router.post("/pair", response_model=PairDeviceResponse, summary="Pair Windows host agent")
def pair(
    body: PairDeviceRequest,
    request: Request,
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> PairDeviceResponse:
    ip = request.client.host if request.client else None
    device, token = pair_device(
        db,
        settings,
        device_id=body.device_id,
        device_secret=body.device_secret,
        ip_address=ip,
    )
    return PairDeviceResponse(
        device_token=token,
        device=_to_device_response(device, settings),
    )


@router.post(
    "/{device_id}/heartbeat",
    response_model=DeviceResponse,
    summary="Send host heartbeat and monitor status",
)
def heartbeat(
    device_id: str,
    body: HeartbeatRequest,
    current_device: Device = Depends(get_current_device),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> DeviceResponse:
    if current_device.device_id != device_id:
        raise HTTPException(
            status_code=status.HTTP_403_FORBIDDEN,
            detail="Token does not match target device.",
        )
    updated = record_heartbeat(
        db,
        device=current_device,
        monitors=body.monitors,
        os_info=body.os_info,
    )
    return _to_device_response(updated, settings)


@router.patch(
    "/{device_id}/settings",
    response_model=DeviceResponse,
    summary="Update device sharing and cursor settings",
)
def update_settings(
    device_id: str,
    body: UpdateDeviceSettingsRequest,
    request: Request,
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> DeviceResponse:
    ip = request.client.host if request.client else None
    device = get_owned_device(db, owner=current_user, device_id=device_id)
    updated = update_device_settings(
        db,
        device=device,
        name=body.name,
        screen_sharing_enabled=body.screen_sharing_enabled,
        cursor_permission_enabled=body.cursor_permission_enabled,
        ip_address=ip,
    )
    return _to_device_response(updated, settings)


@router.patch(
    "/{device_id}/password",
    status_code=status.HTTP_204_NO_CONTENT,
    summary="Change device remote-access password",
)
def update_password(
    device_id: str,
    body: ChangePasswordRequest,
    request: Request,
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> None:
    ip = request.client.host if request.client else None
    device = get_owned_device(db, owner=current_user, device_id=device_id)
    change_device_password(
        db,
        device=device,
        new_access_password=body.new_access_password,
        ip_address=ip,
    )


@router.post(
    "/{device_id}/revoke",
    response_model=DeviceResponse,
    summary="Revoke a device and terminate active sessions",
)
def revoke(
    device_id: str,
    request: Request,
    current_user: User = Depends(get_current_user),
    db: Session = Depends(get_db),
    settings: Settings = Depends(get_settings),
) -> DeviceResponse:
    ip = request.client.host if request.client else None
    device = get_owned_device(db, owner=current_user, device_id=device_id)
    revoked = revoke_device(db, device=device, ip_address=ip)
    return _to_device_response(revoked, settings)
