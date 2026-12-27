-- infra/init.sql already contains these objects for fresh setups
-- rollback (deletes the audit history): DROP MATERIALIZED VIEW mv_model_metrics; DROP TABLE hitl_audit_logs; DROP INDEX idx_jobs_processing;
BEGIN;

-- lets the api find expired leases without scanning finished jobs
CREATE INDEX IF NOT EXISTS idx_jobs_processing
    ON processing_jobs (locked_until)
    WHERE status = 'PROCESSING';

-- one row per reviewed cell; previous_class equals new_class when a prediction was confirmed
CREATE TABLE IF NOT EXISTS hitl_audit_logs (
    id             UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    batch_id       UUID NOT NULL,
    cell_id        UUID NOT NULL REFERENCES detected_cells(id) ON DELETE RESTRICT,
    previous_class TEXT NOT NULL,
    new_class      TEXT NOT NULL,
    reviewed_by    TEXT NOT NULL,
    created_at     TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_audit_cell ON hitl_audit_logs (cell_id);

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

COMMIT;
