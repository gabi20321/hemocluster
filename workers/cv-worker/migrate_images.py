"""copies images from the old upload folder to object storage and records their hashes

apply infra/migrations/005_upload_idempotency.sql first, and stop the api and the worker
python workers/cv-worker/migrate_images.py data/uploads

local files are only read. running it again is safe: finished images are checked and left alone
"""

import hashlib
import sys
from pathlib import Path

import psycopg

import db
from config import load_settings
from image_loader import ImageStore


def migrate_field(
    connection: psycopg.Connection, images: ImageStore, root: Path, field_id: str, key: str, recorded: str | None
) -> str | None:
    """returns the problem, or None when the image is stored and its hash is recorded"""
    path = root / key
    local = path.read_bytes() if path.is_file() else None
    stored = images.read(key)
    if stored is None:
        if local is None:
            return "missing on disk and in storage"
        images.client.put_object(Bucket=images.bucket, Key=key, Body=local)
        stored = images.read(key)
    if stored is None or (local is not None and stored != local):
        return "the stored image differs from the local file"

    digest = hashlib.sha256(stored).hexdigest()
    if recorded is None:
        try:
            connection.execute("UPDATE microscope_fields SET content_sha256 = %s WHERE id = %s", (digest, field_id))
        except psycopg.errors.UniqueViolation:
            return "this slide already has the same image at the same scale"
    elif recorded != digest:
        return "the stored image does not match the recorded hash"
    return None


def main() -> int:
    if len(sys.argv) != 2 or not Path(sys.argv[1]).is_dir():
        print("usage: python migrate_images.py <old upload folder>", file=sys.stderr)
        return 2
    settings = load_settings()
    images = ImageStore(settings)
    problems = 0
    with db.connect(settings.database_url) as connection:
        fields = connection.execute(
            "SELECT id, storage_key, content_sha256 FROM microscope_fields ORDER BY created_at, id"
        ).fetchall()
        for field_id, key, recorded in fields:
            if problem := migrate_field(connection, images, Path(sys.argv[1]), field_id, key, recorded):
                problems += 1
                print(f"PROBLEM {key}: {problem}")
    print(f"{len(fields) - problems} of {len(fields)} images are stored and verified")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
