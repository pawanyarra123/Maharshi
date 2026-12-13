from functools import lru_cache
from typing import Literal

from pydantic import field_validator, model_validator
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    """Environment-driven configuration for the CloudView backend."""

    model_config = SettingsConfigDict(
        env_file=".env",
        env_file_encoding="utf-8",
        case_sensitive=False,
        extra="ignore",
    )

    app_name: str = "CloudView Backend"
    app_version: str = "0.1.0"
    app_env: Literal["development", "staging", "production", "test"] = "development"
    debug: bool = False
    api_v1_prefix: str = "/api/v1"

    host: str = "0.0.0.0"
    port: int = 8000

    # Database
    database_url: str = "sqlite:///./cloudview_dev.db"
    db_pool_size: int = 5
    db_max_overflow: int = 10
    db_echo: bool = False

    # Security & Tokens
    secret_key: str = "dev-insecure-secret-key-change-in-production"
    access_token_expire_minutes: int = 30
    session_token_expire_minutes: int = 15

    # CORS
    cors_origins: list[str] = [
        "http://localhost:5173",
        "http://127.0.0.1:5173",
    ]

    # Device Health
    heartbeat_timeout_seconds: int = 60

    @field_validator("database_url", mode="before")
    @classmethod
    def normalize_database_url(cls, value: str) -> str:
        """Normalize Railway/Heroku-style postgres:// URLs for psycopg v3."""
        if not isinstance(value, str):
            return value
        if value.startswith("postgres://"):
            return value.replace("postgres://", "postgresql+psycopg://", 1)
        if value.startswith("postgresql://") and "+psycopg" not in value:
            return value.replace("postgresql://", "postgresql+psycopg://", 1)
        return value

    @model_validator(mode="after")
    def validate_production_settings(self) -> "Settings":
        """Ensure production deployments do not use insecure defaults."""
        if self.app_env == "production":
            if self.secret_key == "dev-insecure-secret-key-change-in-production":
                raise ValueError("SECRET_KEY must be overridden in production.")
            if self.debug:
                raise ValueError("DEBUG must be False in production.")
        return self

    @property
    def is_sqlite(self) -> bool:
        """Return True if the configured database uses SQLite."""
        return self.database_url.startswith("sqlite")


@lru_cache
def get_settings() -> Settings:
    """Return cached application settings instance."""
    return Settings()
