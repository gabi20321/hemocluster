from collections.abc import Sequence
from dataclasses import dataclass
from uuid import UUID

import numpy as np
import psycopg
from pgvector.psycopg import register_vector
from psycopg.rows import class_row

LEASE_SECONDS = 300
RETRY_DELAY_SECONDS = 10


class LeaseLostError(Exception):
    """another worker or the api took this job over, so its result must be dropped"""


@dataclass(frozen=True)
class Job:
    id: UUID
    attempts: int
    max_attempts: int
    field_id: UUID
    slide_id: UUID
    storage_key: str
    um_per_pixel: float


@dataclass(frozen=True)
class CellRecord:
    bbox_x: int
    bbox_y: int
    bbox_w: int
    bbox_h: int
    area_um2: float
    circularity: float
    nc_ratio: float
    predicted_class: str
    confidence: float
    model_version: str
    embedding: np.ndarray


def connect(database_url: str) -> psycopg.Connection:
    # autocommit keeps transactions explicit, so none stays open during image processing
    connection = psycopg.connect(database_url, autocommit=True, connect_timeout=5)
    register_vector(connection)
    return connection


def claim_job(connection: psycopg.Connection) -> Job | None:
    with connection.transaction(), connection.cursor(row_factory=class_row(Job)) as cursor:
        # on a queued row, locked_until means "do not retry before"
        job = cursor.execute(
            """
            UPDATE processing_jobs AS job
            SET status = 'PROCESSING',
                attempts = job.attempts + 1,
                locked_until = now() + make_interval(secs => %s),
                error_message = NULL
            FROM microscope_fields AS field
            WHERE field.id = job.field_id
              AND job.id = (
                  SELECT id FROM processing_jobs
                  WHERE status = 'QUEUED' AND (locked_until IS NULL OR locked_until <= now())
                  ORDER BY created_at
                  FOR UPDATE SKIP LOCKED
                  LIMIT 1)
            RETURNING job.id, job.attempts, job.max_attempts, job.field_id,
                      field.slide_id, field.storage_key, field.um_per_pixel
            """,
            (LEASE_SECONDS,),
        ).fetchone()
        if job:
            cursor.execute(
                "UPDATE slides SET status = 'PROCESSING', updated_at = now() WHERE id = %s AND status = 'QUEUED'",
                (job.slide_id,),
            )
        return job


def complete_job(
    connection: psycopg.Connection, job: Job, quality_score: float, cells: Sequence[CellRecord]
) -> None:
    with connection.transaction():
        _finish(connection, job, "DONE", None)
        _save_quality(connection, job, quality_score)
        with connection.cursor() as cursor:
            cursor.executemany(
                """
                INSERT INTO detected_cells (
                    field_id, bbox_x, bbox_y, bbox_w, bbox_h, area_um2, circularity, nc_ratio,
                    predicted_class, confidence, model_version, embedding)
                VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
                """,
                [
                    (
                        job.field_id, cell.bbox_x, cell.bbox_y, cell.bbox_w, cell.bbox_h,
                        cell.area_um2, cell.circularity, cell.nc_ratio, cell.predicted_class,
                        cell.confidence, cell.model_version, cell.embedding,
                    )
                    for cell in cells
                ],
            )


def reject_job(connection: psycopg.Connection, job: Job, quality_score: float, reason: str) -> None:
    with connection.transaction():
        _finish(connection, job, "REJECTED_LOW_QUALITY", reason)
        _save_quality(connection, job, quality_score)


def fail_job(connection: psycopg.Connection, job: Job, error: str, *, retryable: bool) -> None:
    with connection.transaction():
        if not retryable:
            _finish(connection, job, "FAILED", error)
        elif job.attempts >= job.max_attempts:
            _finish(connection, job, "DEAD_LETTER", error)
        else:
            _requeue(connection, job, error)


def _finish(connection: psycopg.Connection, job: Job, status: str, error: str | None) -> None:
    # lock the slide first, so two workers finishing together cannot both see the other as pending
    connection.execute("SELECT 1 FROM slides WHERE id = %s FOR UPDATE", (job.slide_id,))
    # attempts identifies this lease: a reclaimed job has a higher number
    updated = connection.execute(
        """
        UPDATE processing_jobs
        SET status = %s, error_message = %s, locked_until = NULL, finished_at = now()
        WHERE id = %s AND status = 'PROCESSING' AND attempts = %s
        """,
        (status, error, job.id, job.attempts),
    )
    _require_lease(updated)
    connection.execute(
        """
        UPDATE slides SET status = 'REVIEW_REQUIRED', updated_at = now()
        WHERE id = %(slide)s AND status IN ('QUEUED', 'PROCESSING')
          AND NOT EXISTS (
              SELECT 1 FROM processing_jobs AS job
              JOIN microscope_fields AS field ON field.id = job.field_id
              WHERE field.slide_id = %(slide)s AND job.status IN ('QUEUED', 'PROCESSING'))
        """,
        {"slide": job.slide_id},
    )


def _requeue(connection: psycopg.Connection, job: Job, error: str) -> None:
    updated = connection.execute(
        """
        UPDATE processing_jobs
        SET status = 'QUEUED', error_message = %s, locked_until = now() + make_interval(secs => %s)
        WHERE id = %s AND status = 'PROCESSING' AND attempts = %s
        """,
        (error, RETRY_DELAY_SECONDS * job.attempts, job.id, job.attempts),
    )
    _require_lease(updated)


def _save_quality(connection: psycopg.Connection, job: Job, quality_score: float) -> None:
    connection.execute(
        "UPDATE microscope_fields SET quality_score = %s WHERE id = %s", (quality_score, job.field_id)
    )


def _require_lease(cursor: psycopg.Cursor) -> None:
    if cursor.rowcount != 1:
        raise LeaseLostError
