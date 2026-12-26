-- infra/init.sql is the 001 baseline and already contains this index for fresh setups
-- rollback: DROP INDEX IF EXISTS idx_cells_embedding_hnsw;
CREATE INDEX IF NOT EXISTS idx_cells_embedding_hnsw
    ON detected_cells USING hnsw (embedding vector_cosine_ops);
