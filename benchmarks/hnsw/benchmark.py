"""Compares exact search with the HNSW index, using the query, vector size and index type of the app.

    workers\\cv-worker\\.venv\\Scripts\\python.exe benchmarks\\hnsw\\benchmark.py

Synthetic cells live in their own schema, which is removed at the end. The app's tables are only read.
Writes results.json and REPORT.md next to this file.
"""

import argparse
import json
import os
import re
import sys
import time
import uuid
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
import psycopg
from dotenv import load_dotenv
from pgvector.psycopg import register_vector

ROOT = Path(__file__).resolve().parents[2]
SCHEMA = "hnsw_benchmark"
MODEL = "synthetic-benchmark"
EF_SEARCH = [20, 40, 80, 160, 320]
# the default of the endpoint, and what the web page asks for (SIMILAR_LIMIT)
LIMITS = [10, 24]
GOOD_RECALL = 0.95

# the search part of SimilarCellsQuery.cs, keep both the same
QUERY = """
    WITH nearest AS MATERIALIZED (
        SELECT id, embedding <=> (SELECT embedding FROM {table} WHERE id = %(cell)s) AS distance
        FROM {table}
        WHERE model_version = %(model)s AND id <> %(cell)s
        ORDER BY distance
        LIMIT %(limit)s)
    SELECT distance FROM nearest WHERE distance IS NOT NULL ORDER BY distance + 0
    """


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--sizes", type=int, nargs="+", default=[10_000, 50_000], help="synthetic vectors per run")
    parser.add_argument("--queries", type=int, default=200, help="different cells to search for")
    parser.add_argument("--repeats", type=int, default=5, help="how often each HNSW search is repeated")
    parser.add_argument("--seed", type=int, default=7)
    parser.add_argument("--output", type=Path, default=Path(__file__).parent)
    args = parser.parse_args()
    if min(args.sizes) < 1000 or args.queries < 1 or args.repeats < 1:
        parser.error("sizes must be at least 1000, queries and repeats at least 1")

    load_dotenv(ROOT / "workers" / "cv-worker" / ".env")
    url = os.environ.get("DATABASE_URL", "")
    try:
        connection = psycopg.connect(url, autocommit=True, connect_timeout=5)
    except psycopg.OperationalError as error:
        sys.exit(
            f"Postgres cannot be reached, so nothing was measured: {str(error).strip().splitlines()[0]}\n"
            "Start it, check DATABASE_URL in workers/cv-worker/.env, then run this again:\n"
            "  docker compose up -d postgres\n"
            f"  {Path(sys.executable)} {' '.join(sys.argv)}"
        )

    with connection:
        # two runs at once would remove each other's schema and slow each other down
        if not connection.execute("SELECT pg_try_advisory_lock(hashtext(%s))", (SCHEMA,)).fetchone()[0]:
            sys.exit("Another benchmark is running on this database.")
        register_vector(connection)
        app = read_app_setup(connection)
        results = {
            "measured_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
            "environment": read_environment(connection),
            "app": app,
            "options": {"queries": args.queries, "repeats": args.repeats, "seed": args.seed},
        }
        try:
            results["synthetic"] = [
                measure_synthetic(connection, app, size, args.queries, args.repeats, args.seed) for size in args.sizes
            ]
        finally:
            # a new connection, because after Ctrl+C this one may be broken
            connection.close()
            with psycopg.connect(url, autocommit=True, connect_timeout=5) as cleaner:
                cleaner.execute(f"DROP SCHEMA IF EXISTS {SCHEMA} CASCADE")
            print("Removed the benchmark schema.")

    with psycopg.connect(url, autocommit=True, connect_timeout=5) as connection:
        register_vector(connection)
        connection.execute("SET default_transaction_read_only = on")
        results["real"] = measure_real(connection, app)

    (args.output / "results.json").write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")
    (args.output / "REPORT.md").write_text(report(results), encoding="utf-8")
    print(f"Saved results.json and REPORT.md in {args.output}")


def read_app_setup(connection: psycopg.Connection) -> dict:
    """Takes the vector size and the index from the app's table, so the benchmark cannot drift away from them."""
    column = connection.execute(
        """
        SELECT format_type(atttypid, atttypmod) FROM pg_attribute
        WHERE attrelid = to_regclass('public.detected_cells') AND attname = 'embedding'
        """
    ).fetchone()
    index = connection.execute(
        "SELECT indexname, indexdef FROM pg_indexes WHERE schemaname = 'public' "
        "AND tablename = 'detected_cells' AND indexdef LIKE '%USING hnsw%'"
    ).fetchone()
    if not column or not index:
        sys.exit("The app's table or its HNSW index is missing. Apply infra/init.sql or infra/migrations first.")

    options = dict(re.findall(r"(m|ef_construction)='?(\d+)", index[1]))
    return {
        "dimensions": int(re.search(r"\d+", column[0]).group()),
        "index_name": index[0],
        "index_method": re.search(r"USING (hnsw .+)$", index[1]).group(1),
        # pgvector's defaults when the index does not set them
        "m": int(options.get("m", 16)),
        "ef_construction": int(options.get("ef_construction", 64)),
    }


def read_environment(connection: psycopg.Connection) -> dict:
    def ask(sql: str) -> str:
        return str(connection.execute(sql).fetchone()[0])

    try:
        # read by postgres itself, so this is the machine or container it really runs in
        cpu = ask("SELECT pg_read_file('/proc/cpuinfo')")
        memory = ask("SELECT pg_read_file('/proc/meminfo')")
        model = re.search(r"model name\s*:\s*(.+)", cpu)
        hardware = {
            "cpu": model.group(1).strip() if model else "unknown",
            "cpu_threads": len(re.findall(r"^processor\s*:", cpu, re.MULTILINE)),
            "memory_gb": round(int(re.search(r"MemTotal:\s*(\d+)", memory).group(1)) / 1024**2, 1),
        }
    except psycopg.Error:
        hardware = {"cpu": "unknown", "cpu_threads": None, "memory_gb": None}

    return hardware | {
        "postgres": ask("SHOW server_version"),
        "pgvector": ask("SELECT extversion FROM pg_extension WHERE extname = 'vector'"),
        "shared_buffers": ask("SHOW shared_buffers"),
        "round_trip_ms": percentiles(timed(connection, "SELECT 1", {}) for _ in range(200))["p50"],
    }


def synthetic_vectors(count: int, dimensions: int, seed: int) -> np.ndarray:
    """Clusters of uneven size with few real degrees of freedom, like the vectors of the cell classifier.

    Evenly random vectors would be about equally far from each other, which no index can sort well.
    """
    random = np.random.default_rng(seed)
    classes, latent = 9, 32
    directions = np.linalg.qr(random.standard_normal((dimensions, latent + 1)))[0].T
    scale = 1 / np.sqrt(np.arange(1, latent + 1))
    scale /= np.linalg.norm(scale)
    shares = 1 / np.arange(1, classes + 1)
    centers = random.standard_normal((classes, latent)) * scale * 0.55
    members = random.choice(classes, size=count, p=shares / shares.sum())
    position = centers[members] + random.standard_normal((count, latent)) * scale * 0.23
    vectors = (directions[0] + position @ directions[1:]).astype(np.float32)
    return vectors / np.linalg.norm(vectors, axis=1, keepdims=True)


def measure_synthetic(
    connection: psycopg.Connection, app: dict, size: int, queries: int, repeats: int, seed: int
) -> dict:
    print(f"{size:,} synthetic vectors")
    table = f"{SCHEMA}.cells"
    vectors = synthetic_vectors(size, app["dimensions"], seed)
    random = np.random.default_rng(seed)
    ids = [uuid.UUID(bytes=random.bytes(16)) for _ in range(size)]

    # also removes what a killed run left behind
    connection.execute(f"DROP SCHEMA IF EXISTS {SCHEMA} CASCADE")
    connection.execute(f"CREATE SCHEMA {SCHEMA}")
    # the same columns as the real table, because the width of a row decides how fast a full scan is
    connection.execute(
        f"CREATE TABLE {table} (LIKE public.detected_cells INCLUDING DEFAULTS INCLUDING CONSTRAINTS INCLUDING STORAGE)"
    )
    columns = (
        "id, field_id, bbox_x, bbox_y, bbox_w, bbox_h, area_um2, circularity, nc_ratio, "
        "predicted_class, confidence, model_version, embedding"
    )
    with connection.cursor() as cursor, cursor.copy(f"COPY {table} ({columns}) FROM STDIN") as copy:
        for cell_id, vector in zip(ids, vectors):
            copy.write_row((cell_id, cell_id, 1, 1, 20, 20, 80.0, 0.9, 0.4, "RBC", 0.9, MODEL, vector))
    connection.execute(f"ALTER TABLE {table} ADD PRIMARY KEY (id)")
    connection.execute(f"VACUUM ANALYZE {table}")

    cells = [ids[position] for position in random.choice(size, size=min(queries, size), replace=False)]
    query = QUERY.format(table=table)

    # measured before the index exists, so postgres has no other choice than to compare every vector
    exact, truth = {}, {}
    for limit in LIMITS:
        exact[limit], truth[limit] = measure(connection, query, MODEL, cells, limit, repeats=1)
        print(f"  exact, top {limit}: p50 {exact[limit]['p50']} ms")
    exact_plan = plan(connection, query, MODEL, cells[0], LIMITS[-1])

    # one process, because parallel builds need more shared memory than a docker container has by default
    connection.execute("SET max_parallel_maintenance_workers = 0")
    connection.execute("SET maintenance_work_mem = '1GB'")
    started = time.perf_counter()
    connection.execute(f"CREATE INDEX {app['index_name']} ON {table} USING {app['index_method']}")
    build_seconds = time.perf_counter() - started
    connection.execute(f"VACUUM ANALYZE {table}")
    print(f"  index built in {build_seconds:.1f} s")

    index_bytes, table_bytes = connection.execute(
        "SELECT pg_relation_size(%s::regclass), pg_table_size(%s::regclass)",
        (f"{SCHEMA}.{app['index_name']}", table),
    ).fetchone()
    return {
        "vectors": size,
        "queries": len(cells),
        "table_bytes": table_bytes,
        "index_bytes": index_bytes,
        "index_build_seconds": round(build_seconds, 1),
        "exact_plan": exact_plan,
        "exact": [{"limit": limit} | exact[limit] for limit in LIMITS],
        "hnsw": measure_index(connection, app, query, MODEL, cells, truth, repeats),
    }


def measure_index(
    connection: psycopg.Connection, app: dict, query: str, model: str, cells: list, truth: dict, repeats: int
) -> list[dict]:
    rows = []
    # the app sets this too
    connection.execute("SET hnsw.iterative_scan = 'relaxed_order'")
    for ef_search in EF_SEARCH:
        connection.execute(f"SET hnsw.ef_search = {ef_search}")
        for limit in truth:
            own_choice = app["index_name"] in plan(connection, query, model, cells[0], limit)
            # small tables would be scanned completely, which says nothing about the index
            connection.execute("SET enable_seqscan = off")
            if app["index_name"] not in plan(connection, query, model, cells[0], limit):
                raise RuntimeError("postgres did not use the HNSW index, so there is nothing to compare")
            latency, found = measure(connection, query, model, cells, limit, repeats)
            connection.execute("RESET enable_seqscan")

            recalls = [recall(result, exact) for result, exact in zip(found, truth[limit])]
            rows.append(
                {"ef_search": ef_search, "limit": limit}
                | latency
                | {
                    "recall": round(float(np.mean(recalls)), 4),
                    "worst_recall": round(min(recalls), 4),
                    "missed_completely": sum(value == 0 for value in recalls),
                    "chosen_by_postgres": own_choice,
                }
            )
            print(f"  ef_search {ef_search}, top {limit}: p50 {latency['p50']} ms, recall {rows[-1]['recall']}")
    return rows


def measure_real(connection: psycopg.Connection, app: dict) -> list[dict]:
    """Read-only. Every model version is searched on its own, as the app does."""
    models = connection.execute(
        "SELECT model_version, count(embedding) FROM public.detected_cells WHERE embedding IS NOT NULL "
        "GROUP BY model_version HAVING count(embedding) > %s ORDER BY 2 DESC, 1",
        (max(LIMITS),),
    ).fetchall()
    query = QUERY.format(table="public.detected_cells")
    results = []
    for model, count in models:
        print(f"{count} real vectors of {model}")
        cells = [
            row[0]
            for row in connection.execute(
                "SELECT id FROM public.detected_cells WHERE model_version = %s AND embedding IS NOT NULL "
                "ORDER BY id LIMIT 200",
                (model,),
            )
        ]
        # turns off only the HNSW index, the primary key is not needed for so few rows
        connection.execute("SET enable_indexscan = off")
        measured = {limit: measure(connection, query, model, cells, limit, repeats=1) for limit in LIMITS}
        connection.execute("RESET enable_indexscan")
        truth = {limit: found for limit, (_, found) in measured.items()}
        results.append(
            {
                "model_version": model,
                "vectors": count,
                "queries": len(cells),
                "exact": [{"limit": limit} | latency for limit, (latency, _) in measured.items()],
                "hnsw": measure_index(connection, app, query, model, cells, truth, repeats=1),
            }
        )
    return results


def measure(
    connection: psycopg.Connection, query: str, model: str, cells: list, limit: int, repeats: int
) -> tuple[dict, list[list[float]]]:
    """Returns the latency and the distances found for each cell."""
    parameters = [{"cell": cell, "model": model, "limit": limit} for cell in cells]
    # the first searches read from disk, and are not what a user sees later
    for warm_up in parameters[:20]:
        connection.execute(query, warm_up, prepare=False).fetchall()

    times, found = [], []
    for repeat in range(repeats):
        for values in parameters:
            started = time.perf_counter()
            # not prepared, because the app does not prepare its queries either
            rows = connection.execute(query, values, prepare=False).fetchall()
            times.append((time.perf_counter() - started) * 1000)
            if repeat == 0:
                found.append([row[0] for row in rows])
    return percentiles(times) | {"searches": len(times)}, found


def timed(connection: psycopg.Connection, sql: str, parameters: dict) -> float:
    started = time.perf_counter()
    connection.execute(sql, parameters, prepare=False).fetchall()
    return (time.perf_counter() - started) * 1000


def percentiles(times) -> dict:
    p50, p95, p99 = np.percentile(list(times), [50, 95, 99])
    return {"p50": round(float(p50), 2), "p95": round(float(p95), 2), "p99": round(float(p99), 2)}


def recall(found: list[float], exact: list[float]) -> float:
    """Share of the true nearest cells that were found. Compares distances, so equally near cells count as equal."""
    return sum(distance <= exact[-1] + 1e-7 for distance in found) / len(exact)


def plan(connection: psycopg.Connection, query: str, model: str, cell: uuid.UUID, limit: int) -> str:
    rows = connection.execute("EXPLAIN (COSTS OFF) " + query, {"cell": cell, "model": model, "limit": limit}).fetchall()
    return "\n".join(row[0] for row in rows)


def report(results: dict) -> str:
    environment, app, options = results["environment"], results["app"], results["options"]
    largest = max(results["synthetic"], key=lambda run: run["vectors"])
    page = [row for row in largest["hnsw"] if row["limit"] == max(LIMITS)]
    exact = next(row for row in largest["exact"] if row["limit"] == max(LIMITS))
    default = next(row for row in page if row["ef_search"] == 40)
    good = next((row for row in page if row["recall"] >= GOOD_RECALL), None)

    def speedup(row: dict) -> str:
        return f"{exact['p50'] / row['p50']:.0f} times faster than the exact search"

    lines = [
        "# HNSW benchmark",
        "",
        "Written by `benchmark.py` from `results.json`. Every number was measured in this run, none is estimated.",
        "",
        "## Result",
        "",
        f"For {largest['vectors']:,} synthetic vectors and the top {max(LIMITS)} that the web page asks for:",
        "",
        f"- **Exact search:** {exact['p50']} ms (p50), {exact['p99']} ms (p99), always complete.",
        f"- **HNSW with `ef_search` 40**, pgvector's default and what the app uses: {default['p50']} ms (p50), "
        f"{speedup(default)}, and it finds {default['recall']:.1%} of the true nearest cells.",
    ]
    if good is None:
        lines.append(f"- No tested `ef_search` reached a recall of {GOOD_RECALL:.0%}.")
    elif good is default or good["ef_search"] < default["ef_search"]:
        lines.append(f"- **Recommendation:** keep the default, it already reaches a recall of {GOOD_RECALL:.0%}.")
    else:
        lines.append(
            f"- **Recommendation:** `ef_search` {good['ef_search']}, the smallest tested value with a recall of at "
            f"least {GOOD_RECALL:.0%}: {good['recall']:.1%} in {good['p50']} ms (p50), {speedup(good)}."
        )
    # the fast numbers only reach the user when postgres decides for the index without being told to
    for run in results["synthetic"]:
        used = all(row["chosen_by_postgres"] for row in run["hnsw"] if row["ef_search"] == 40)
        choice = "uses the index by itself" if used else (
            "still chose the exact search by itself, so the app is as slow as the exact search there"
        )
        lines.append(f"- **In the app, with {run['vectors']:,} vectors:** Postgres {choice}.")
    lines += [
        "",
        "## Setup",
        "",
        "| | |",
        "|---|---|",
        f"| Measured | {results['measured_at']} |",
        f"| CPU | {environment['cpu']}, {environment['cpu_threads']} threads |",
        f"| Memory available to Postgres | {environment['memory_gb']} GB, `shared_buffers` {environment['shared_buffers']} |",
        f"| Versions | PostgreSQL {environment['postgres']}, pgvector {environment['pgvector']} |",
        f"| Vectors | {app['dimensions']} dimensions, cosine distance (`<=>`) |",
        f"| Index | `{app['index_method']}`, `m` {app['m']}, `ef_construction` {app['ef_construction']} |",
        f"| Query | the search of `SimilarCellsQuery.cs`, with `hnsw.iterative_scan = relaxed_order` |",
        f"| Searches | {largest['queries']} different cells, each HNSW search repeated {options['repeats']} times, "
        "one at a time |",
        f"| Fastest possible answer | {environment['round_trip_ms']} ms (p50) for `SELECT 1`, included in all times |",
        "",
        "Recall is the share of the true nearest cells that the index found, compared with the exact search.",
        "All HNSW rows were measured with the exact search switched off, also where Postgres would not pick the index.",
        "\"Found none\" counts the cells for which the index returned not one of the true nearest cells.",
    ]
    for run in results["synthetic"]:
        lines += [
            "",
            f"## Synthetic: {run['vectors']:,} vectors",
            "",
            f"Index: built in {run['index_build_seconds']} s by one process, {run['index_bytes'] / 1024**2:.0f} MB. "
            f"Table: {run['table_bytes'] / 1024**2:.0f} MB.",
            "",
            *table(run),
        ]
    lines += [
        "",
        "## Real embeddings",
        "",
        "Read-only, on the app's own table and index. These sets are far too small to judge speed, "
        "they only show that the index works on real cells.",
    ]
    if not results["real"]:
        lines += ["", f"No model version has more than {max(LIMITS)} embeddings yet, so nothing was measured."]
    for run in results["real"]:
        lines += ["", f"### {run['model_version']}: {run['vectors']} vectors", "", *table(run)]
    lines += [
        "",
        "## Limits of this benchmark",
        "",
        "- The synthetic vectors form uneven clusters like real cells, but they are not real cells. "
        "Measure again once there are thousands of real ones.",
        "- One search at a time, on a computer that also ran other programs. "
        "p99 of the exact search rests on few searches.",
        "- The index was built after all rows were there. An index that grows row by row can differ a little.",
        "",
    ]
    return "\n".join(lines)


def table(run: dict) -> list[str]:
    lines = [
        "| Search | Top | p50 ms | p95 ms | p99 ms | Recall | Found none | Postgres picks the index itself |",
        "|---|---|---|---|---|---|---|---|",
    ]
    for row in run["exact"]:
        lines.append(f"| exact | {row['limit']} | {row['p50']} | {row['p95']} | {row['p99']} | 100% | 0 of {run['queries']} | |")
    for row in sorted(run["hnsw"], key=lambda row: (row["limit"], row["ef_search"])):
        lines.append(
            f"| HNSW, `ef_search` {row['ef_search']} | {row['limit']} | {row['p50']} | {row['p95']} | {row['p99']} "
            f"| {row['recall']:.1%} | {row['missed_completely']} of {run['queries']} | {'yes' if row['chosen_by_postgres'] else 'no'} |"
        )
    return lines


if __name__ == "__main__":
    main()
