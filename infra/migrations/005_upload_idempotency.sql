-- infra/init.sql already contains these objects for fresh setups
-- apply before starting an api version that detects repeated uploads, older versions keep working afterwards
-- then run workers/cv-worker/migrate_images.py to fill in the hash of existing images
-- rollback: DROP INDEX idx_fields_content; ALTER TABLE microscope_fields DROP COLUMN content_sha256;
BEGIN;

-- null only for images uploaded before this migration
ALTER TABLE microscope_fields ADD COLUMN IF NOT EXISTS content_sha256 TEXT
    CHECK (content_sha256 ~ '^[0-9a-f]{64}$');

-- the scale is part of the key, because analysing the same image at another scale gives other results
CREATE UNIQUE INDEX IF NOT EXISTS idx_fields_content
    ON microscope_fields (slide_id, content_sha256, um_per_pixel);

COMMIT;
