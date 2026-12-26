CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS pgcrypto;

CREATE TABLE slides (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    external_sample_id TEXT NOT NULL UNIQUE,
    status             TEXT NOT NULL DEFAULT 'QUEUED'
                       CHECK (status IN ('QUEUED', 'PROCESSING', 'REVIEW_REQUIRED', 'SIGNED_OFF')),
    created_at         TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at         TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE microscope_fields (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    slide_id        UUID NOT NULL REFERENCES slides(id) ON DELETE RESTRICT,
    storage_key     TEXT NOT NULL,
    um_per_pixel    DOUBLE PRECISION NOT NULL CHECK (um_per_pixel > 0),
    quality_score   DOUBLE PRECISION,
    created_at      TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE processing_jobs (
    id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    field_id      UUID NOT NULL REFERENCES microscope_fields(id) ON DELETE RESTRICT,
    status        TEXT NOT NULL DEFAULT 'QUEUED'
                  CHECK (status IN ('QUEUED', 'PROCESSING', 'DONE', 'REJECTED_LOW_QUALITY', 'FAILED', 'DEAD_LETTER')),
    attempts      INT NOT NULL DEFAULT 0,
    max_attempts  INT NOT NULL DEFAULT 3,
    locked_until  TIMESTAMPTZ,
    error_message TEXT,
    created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
    finished_at   TIMESTAMPTZ
);

CREATE INDEX idx_jobs_queued
    ON processing_jobs (created_at)
    WHERE status = 'QUEUED';

CREATE TABLE detected_cells (
    id               UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    field_id         UUID NOT NULL REFERENCES microscope_fields(id) ON DELETE RESTRICT,
    bbox_x           INT NOT NULL,
    bbox_y           INT NOT NULL,
    bbox_w           INT NOT NULL,
    bbox_h           INT NOT NULL,
    area_um2         DOUBLE PRECISION NOT NULL,
    circularity      DOUBLE PRECISION NOT NULL,
    nc_ratio         DOUBLE PRECISION NOT NULL,
    predicted_class  TEXT NOT NULL,
    final_class      TEXT,
    confidence       DOUBLE PRECISION NOT NULL CHECK (confidence BETWEEN 0 AND 1),
    model_version    TEXT NOT NULL,
    embedding        vector(512),
    created_at       TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX idx_cells_field ON detected_cells (field_id);

-- cosine distance, matching the <=> operator used by similar cell search
CREATE INDEX IF NOT EXISTS idx_cells_embedding_hnsw
    ON detected_cells USING hnsw (embedding vector_cosine_ops);
