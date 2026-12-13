from collections.abc import Generator

from sqlalchemy import Engine, MetaData, create_engine, text
from sqlalchemy.orm import DeclarativeBase, Session, sessionmaker

from app.config import Settings, get_settings

# Consistent constraint naming convention for Alembic migrations
NAMING_CONVENTION = {
    "ix": "ix_%(column_0_label)s",
    "uq": "uq_%(table_name)s_%(column_0_name)s",
    "ck": "ck_%(table_name)s_%(constraint_name)s",
    "fk": "fk_%(table_name)s_%(column_0_name)s_%(referred_table_name)s",
    "pk": "pk_%(table_name)s",
}


class Base(DeclarativeBase):
    """Base class for all SQLAlchemy ORM models."""

    metadata = MetaData(naming_convention=NAMING_CONVENTION)


def create_db_engine(settings: Settings | None = None) -> Engine:
    """Create a SQLAlchemy engine configured for SQLite or PostgreSQL."""
    cfg = settings or get_settings()
    if cfg.is_sqlite:
        return create_engine(
            cfg.database_url,
            echo=cfg.db_echo,
            connect_args={"check_same_thread": False},
        )
    return create_engine(
        cfg.database_url,
        echo=cfg.db_echo,
        pool_size=cfg.db_pool_size,
        max_overflow=cfg.db_max_overflow,
        pool_pre_ping=True,
    )


engine = create_db_engine()
SessionLocal = sessionmaker(autocommit=False, autoflush=False, bind=engine)


def get_db() -> Generator[Session, None, None]:
    """FastAPI dependency that provides a scoped database session."""
    db = SessionLocal()
    try:
        yield db
    finally:
        db.close()


def check_db_connection(db: Session | None = None) -> bool:
    """Verify database connectivity by executing a lightweight SELECT 1 query."""
    own_session = db is None
    session = db or SessionLocal()
    try:
        session.execute(text("SELECT 1"))
        return True
    except Exception:
        return False
    finally:
        if own_session:
            session.close()


def init_db(target_engine: Engine | None = None) -> None:
    """Create all database tables (primarily for development and testing)."""
    import app.models  # noqa: F401  # Ensure all models are registered on Base.metadata

    Base.metadata.create_all(bind=target_engine or engine)
