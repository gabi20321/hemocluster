-- infra/init.sql already contains these objects for fresh setups
-- apply before starting an api version that supports undo, older versions keep working afterwards
-- rollback (forgets which entries were undos): DROP INDEX idx_audit_reverts_once; DROP INDEX idx_audit_batch; ALTER TABLE hitl_audit_logs DROP COLUMN reverts_batch_id;
BEGIN;

-- set only on entries written by an undo; undone entries are never changed or deleted
ALTER TABLE hitl_audit_logs ADD COLUMN IF NOT EXISTS reverts_batch_id UUID;

CREATE INDEX IF NOT EXISTS idx_audit_batch ON hitl_audit_logs (batch_id);

-- a batch can be undone only once
CREATE UNIQUE INDEX IF NOT EXISTS idx_audit_reverts_once
    ON hitl_audit_logs (reverts_batch_id, cell_id)
    WHERE reverts_batch_id IS NOT NULL;

COMMIT;
