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
    created_at      TIMESTAMPTZ NOT NULL DEFAULT now(),
    -- null only for images uploaded before migration 005
    content_sha256  TEXT CHECK (content_sha256 ~ '^[0-9a-f]{64}$')
);

-- the scale is part of the key, because analysing the same image at another scale gives other results
CREATE UNIQUE INDEX IF NOT EXISTS idx_fields_content
    ON microscope_fields (slide_id, content_sha256, um_per_pixel);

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

-- lets the api find expired leases without scanning finished jobs
CREATE INDEX IF NOT EXISTS idx_jobs_processing
    ON processing_jobs (locked_until)
    WHERE status = 'PROCESSING';

CREATE TABLE IF NOT EXISTS users (
    id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    username      TEXT NOT NULL,
    password_hash TEXT NOT NULL,
    role          TEXT NOT NULL CHECK (role IN ('VIEWER', 'REVIEWER', 'ADMIN')),
    disabled_at   TIMESTAMPTZ,
    created_at    TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- Ana and ana are the same person
CREATE UNIQUE INDEX IF NOT EXISTS idx_users_username ON users (lower(username));

-- one row per reviewed cell; previous_class equals new_class when a prediction was confirmed
CREATE TABLE IF NOT EXISTS hitl_audit_logs (
    id             UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    batch_id       UUID NOT NULL,
    cell_id        UUID NOT NULL REFERENCES detected_cells(id) ON DELETE RESTRICT,
    previous_class TEXT NOT NULL,
    new_class      TEXT NOT NULL,
    reviewed_by    TEXT NOT NULL,
    created_at     TIMESTAMPTZ NOT NULL DEFAULT now(),
    -- set only on entries written by an undo; undone entries are never changed or deleted
    reverts_batch_id UUID,
    -- null only for reviews from before logins existed, when reviewed_by was typed by hand
    reviewer_id UUID REFERENCES users(id) ON DELETE RESTRICT
);

CREATE INDEX IF NOT EXISTS idx_audit_cell ON hitl_audit_logs (cell_id);

CREATE INDEX IF NOT EXISTS idx_audit_batch ON hitl_audit_logs (batch_id);

-- a batch can be undone only once
CREATE UNIQUE INDEX IF NOT EXISTS idx_audit_reverts_once
    ON hitl_audit_logs (reverts_batch_id, cell_id)
    WHERE reverts_batch_id IS NOT NULL;

-- one signature per slide; signed_by keeps the name as it was when signing
CREATE TABLE IF NOT EXISTS slide_sign_offs (
    slide_id       UUID PRIMARY KEY REFERENCES slides(id) ON DELETE RESTRICT,
    state_sha256   TEXT NOT NULL CHECK (state_sha256 ~ '^[0-9a-f]{64}$'),
    -- says how the hash was computed, see SlideState.cs
    format_version INT NOT NULL,
    signed_by_id   UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    signed_by      TEXT NOT NULL,
    signed_at      TIMESTAMPTZ NOT NULL
);

-- only reviewed cells have a known true class, so recall ignores mistakes nobody has reviewed
CREATE MATERIALIZED VIEW IF NOT EXISTS mv_model_metrics AS
SELECT cell.model_version,
       class.name AS cell_class,
       count(*) FILTER (WHERE cell.predicted_class = cell.final_class)::int AS true_positives,
       count(*) FILTER (WHERE cell.predicted_class = class.name)::int AS predicted_count,
       count(*) FILTER (WHERE cell.final_class = class.name)::int AS actual_count
FROM detected_cells cell
-- union removes duplicates, so a correct prediction counts once and a wrong one counts for both classes
CROSS JOIN LATERAL (SELECT cell.predicted_class UNION SELECT cell.final_class) AS class(name)
WHERE cell.final_class IS NOT NULL
GROUP BY cell.model_version, class.name;

-- refresh concurrently requires a unique index
CREATE UNIQUE INDEX IF NOT EXISTS idx_model_metrics_key
    ON mv_model_metrics (model_version, cell_class);
