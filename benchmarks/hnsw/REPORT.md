# HNSW benchmark

Written by `benchmark.py` from `results.json`. Every number was measured in this run, none is estimated.

## Result

For 50,000 synthetic vectors and the top 24 that the web page asks for:

- **Exact search:** 541.5 ms (p50), 954.98 ms (p99), always complete.
- **HNSW with `ef_search` 40**, pgvector's default and what the app uses: 5.38 ms (p50), 101 times faster than the exact search, and it finds 99.3% of the true nearest cells.
- **Recommendation:** keep the default, it already reaches a recall of 95%.
- **In the app, with 10,000 vectors:** Postgres still chose the exact search by itself, so the app is as slow as the exact search there.
- **In the app, with 50,000 vectors:** Postgres uses the index by itself.

## Setup

| | |
|---|---|
| Measured | 2026-12-27T21:38:16+00:00 |
| CPU | 12th Gen Intel(R) Core(TM) i5-12450H, 12 threads |
| Memory available to Postgres | 7.6 GB, `shared_buffers` 128MB |
| Versions | PostgreSQL 17.12 (Debian 17.12-1.pgdg13+1), pgvector 1.0.0 |
| Vectors | 512 dimensions, cosine distance (`<=>`) |
| Index | `hnsw (embedding vector_cosine_ops)`, `m` 16, `ef_construction` 64 |
| Query | the search of `SimilarCellsQuery.cs`, with `hnsw.iterative_scan = relaxed_order` |
| Searches | 200 different cells, each HNSW search repeated 5 times, one at a time |
| Fastest possible answer | 0.98 ms (p50) for `SELECT 1`, included in all times |

Recall is the share of the true nearest cells that the index found, compared with the exact search.
All HNSW rows were measured with the exact search switched off, also where Postgres would not pick the index.
"Found none" counts the cells for which the index returned not one of the true nearest cells.

## Synthetic: 10,000 vectors

Index: built in 3.0 s by one process, 26 MB. Table: 28 MB.

| Search | Top | p50 ms | p95 ms | p99 ms | Recall | Found none | Postgres picks the index itself |
|---|---|---|---|---|---|---|---|
| exact | 10 | 45.26 | 72.69 | 88.55 | 100% | 0 of 200 | |
| exact | 24 | 47.8 | 82.13 | 115.56 | 100% | 0 of 200 | |
| HNSW, `ef_search` 20 | 10 | 2.93 | 7.15 | 9.52 | 99.9% | 0 of 200 | yes |
| HNSW, `ef_search` 40 | 10 | 3.24 | 7.85 | 10.44 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 80 | 10 | 4.33 | 10.34 | 13.06 | 100.0% | 0 of 200 | yes |
| HNSW, `ef_search` 160 | 10 | 4.71 | 7.49 | 8.72 | 100.0% | 0 of 200 | yes |
| HNSW, `ef_search` 320 | 10 | 6.7 | 13.93 | 16.67 | 100.0% | 0 of 200 | yes |
| HNSW, `ef_search` 20 | 24 | 3.98 | 9.2 | 13.07 | 99.9% | 0 of 200 | yes |
| HNSW, `ef_search` 40 | 24 | 3.34 | 6.16 | 8.41 | 99.9% | 0 of 200 | no |
| HNSW, `ef_search` 80 | 24 | 5.17 | 10.06 | 13.02 | 100.0% | 0 of 200 | yes |
| HNSW, `ef_search` 160 | 24 | 4.48 | 7.16 | 9.03 | 100.0% | 0 of 200 | yes |
| HNSW, `ef_search` 320 | 24 | 6.65 | 11.61 | 14.33 | 100.0% | 0 of 200 | yes |

## Synthetic: 50,000 vectors

Index: built in 55.7 s by one process, 130 MB. Table: 141 MB.

| Search | Top | p50 ms | p95 ms | p99 ms | Recall | Found none | Postgres picks the index itself |
|---|---|---|---|---|---|---|---|
| exact | 10 | 453.76 | 793.55 | 858.92 | 100% | 0 of 200 | |
| exact | 24 | 541.5 | 840.66 | 954.98 | 100% | 0 of 200 | |
| HNSW, `ef_search` 20 | 10 | 4.68 | 8.59 | 11.62 | 99.2% | 0 of 200 | yes |
| HNSW, `ef_search` 40 | 10 | 5.43 | 11.54 | 13.94 | 99.4% | 0 of 200 | yes |
| HNSW, `ef_search` 80 | 10 | 6.05 | 9.9 | 12.57 | 99.5% | 0 of 200 | yes |
| HNSW, `ef_search` 160 | 10 | 9.65 | 17.2 | 20.93 | 99.6% | 0 of 200 | yes |
| HNSW, `ef_search` 320 | 10 | 11.57 | 21.07 | 28.27 | 99.6% | 0 of 200 | yes |
| HNSW, `ef_search` 20 | 24 | 5.88 | 10.71 | 14.33 | 99.3% | 0 of 200 | yes |
| HNSW, `ef_search` 40 | 24 | 5.38 | 8.45 | 10.58 | 99.3% | 0 of 200 | yes |
| HNSW, `ef_search` 80 | 24 | 7.28 | 12.77 | 15.81 | 99.6% | 0 of 200 | yes |
| HNSW, `ef_search` 160 | 24 | 9.96 | 17.05 | 19.82 | 99.7% | 0 of 200 | yes |
| HNSW, `ef_search` 320 | 24 | 9.38 | 17.26 | 21.45 | 99.7% | 0 of 200 | yes |

## Real embeddings

Read-only, on the app's own table and index. These sets are far too small to judge speed, they only show that the index works on real cells.

### baseline-lab-hist-v1: 205 vectors

| Search | Top | p50 ms | p95 ms | p99 ms | Recall | Found none | Postgres picks the index itself |
|---|---|---|---|---|---|---|---|
| exact | 10 | 2.69 | 4.84 | 6.08 | 100% | 0 of 200 | |
| exact | 24 | 2.85 | 4.13 | 4.99 | 100% | 0 of 200 | |
| HNSW, `ef_search` 20 | 10 | 1.82 | 3.24 | 3.66 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 40 | 10 | 2.39 | 3.85 | 4.39 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 80 | 10 | 1.63 | 2.57 | 3.23 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 160 | 10 | 1.7 | 2.86 | 10.37 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 320 | 10 | 2.31 | 4.71 | 8.15 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 20 | 24 | 2.63 | 3.96 | 4.64 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 40 | 24 | 1.7 | 2.51 | 3.54 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 80 | 24 | 1.9 | 4.21 | 5.59 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 160 | 24 | 2.07 | 3.51 | 4.34 | 100.0% | 0 of 200 | no |
| HNSW, `ef_search` 320 | 24 | 1.98 | 3.16 | 4.59 | 100.0% | 0 of 200 | no |

### detector-v1+resnet18-pbc-v1: 43 vectors

| Search | Top | p50 ms | p95 ms | p99 ms | Recall | Found none | Postgres picks the index itself |
|---|---|---|---|---|---|---|---|
| exact | 10 | 1.71 | 3.1 | 3.25 | 100% | 0 of 43 | |
| exact | 24 | 1.86 | 2.92 | 3.35 | 100% | 0 of 43 | |
| HNSW, `ef_search` 20 | 10 | 1.46 | 2.64 | 2.82 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 40 | 10 | 1.23 | 1.92 | 1.99 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 80 | 10 | 1.74 | 2.86 | 3.14 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 160 | 10 | 1.78 | 2.22 | 2.41 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 320 | 10 | 2.66 | 4.64 | 5.81 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 20 | 24 | 1.53 | 3.61 | 4.81 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 40 | 24 | 1.71 | 2.31 | 2.82 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 80 | 24 | 4.17 | 9.53 | 10.29 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 160 | 24 | 1.65 | 2.87 | 5.31 | 100.0% | 0 of 43 | no |
| HNSW, `ef_search` 320 | 24 | 2.25 | 3.26 | 4.02 | 100.0% | 0 of 43 | no |

## Limits of this benchmark

- The synthetic vectors form uneven clusters like real cells, but they are not real cells. Measure again once there are thousands of real ones.
- One search at a time, on a computer that also ran other programs. p99 of the exact search rests on few searches.
- The index was built after all rows were there. An index that grows row by row can differ a little.
