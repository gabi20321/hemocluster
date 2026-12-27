-- infra/init.sql already contains these objects for fresh setups
-- apply after 005 and before starting an api version with logins, older versions keep working afterwards
-- rollback (deletes all users and signatures): DROP TABLE slide_sign_offs; ALTER TABLE hitl_audit_logs DROP COLUMN reviewer_id; DROP TABLE users;
BEGIN;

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

-- null only for reviews from before logins existed, when reviewed_by was typed by hand
ALTER TABLE hitl_audit_logs ADD COLUMN IF NOT EXISTS reviewer_id UUID REFERENCES users(id) ON DELETE RESTRICT;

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

COMMIT;
