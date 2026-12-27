import os
from dataclasses import dataclass, field
from pathlib import Path

from dotenv import load_dotenv

# opencv reads this once on import, so config must load before any module that imports cv2;
# it stops small files that decode to huge images
os.environ.setdefault("OPENCV_IO_MAX_IMAGE_PIXELS", str(50_000_000))

WORKER_DIR = Path(__file__).resolve().parent


@dataclass(frozen=True)
class Settings:
    database_url: str
    s3_endpoint_url: str
    s3_bucket: str
    s3_access_key: str
    s3_secret_key: str = field(repr=False)


def load_settings() -> Settings:
    # real environment variables win over .env, so containers can override it
    load_dotenv(WORKER_DIR / ".env")
    return Settings(
        database_url=_require("DATABASE_URL"),
        s3_endpoint_url=_require("S3_ENDPOINT_URL"),
        s3_bucket=_require("S3_BUCKET"),
        s3_access_key=_require("S3_ACCESS_KEY"),
        s3_secret_key=_require("S3_SECRET_KEY"),
    )


def _require(name: str) -> str:
    value = os.environ.get(name)
    if not value:
        raise RuntimeError(f"missing environment variable {name}")
    return value
