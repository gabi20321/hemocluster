# HemoCluster

> **Research and demo use only — not for diagnosis.**

HemoCluster helps a person review microscope images of blood smears. It finds and classifies the cells in an image, shows visually similar cells side by side, and lets a reviewer correct many of them at once. A finished slide is signed off, and any later change to it can be detected.

![The workspace: slides on the left, the field with its cells in the middle, the hemogram and similar cells on the right](docs/images/workspace.jpg)

<sub>Real images from the BCCD dataset, analysed by the worker of this repository. Nothing in the photos is mock data.</sub>

## How it works

```mermaid
flowchart LR
    UI["Web page<br/>React + Vite, port 5173"]
    API["API<br/>.NET 10, port 5119"]
    DB[("PostgreSQL 17 + pgvector<br/>port 5433")]
    S3[("MinIO (pgsty/minio)<br/>port 9000")]
    W["Worker<br/>Python + ONNX"]

    UI -- "HTTP, asks for news every 3 seconds" --> API
    API -- "slides, jobs, reviews, vector search" --> DB
    API -- "stores and serves images" --> S3
    W -- "takes queued jobs, writes cells and embeddings" --> DB
    W -- "reads images" --> S3
```

1. An upload stores the image in MinIO and adds a job to a queue table in PostgreSQL.
2. The worker takes the job, checks the image quality, finds the cells, measures and classifies them, and saves an embedding (512 numbers that describe how the cell looks) for each one.
3. The page asks the API every 3 seconds whether something changed. There is no SignalR and no WebSocket.
4. "Similar cells" searches the embeddings by cosine distance with an HNSW index.

| Folder | Contents |
|---|---|
| `src/` | API, in the layers `Domain`, `Application`, `Infrastructure` and `Api` |
| `web/` | Web page |
| `workers/cv-worker/` | Worker and the two trained models |
| `ml/` | Training and evaluation of the models |
| `infra/` | Database schema and migrations |
| `tests/` | Integration tests |
| `benchmarks/hnsw/` | Benchmark of the vector search |

## Quickstart

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/), the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Python 3.12](https://www.python.org/downloads/) and [Node.js 24 or newer](https://nodejs.org/). The commands are for PowerShell and start in the root folder of the repository.

**1. Settings.** Copy both templates:

```powershell
Copy-Item .env.example .env
Copy-Item workers/cv-worker/.env.example workers/cv-worker/.env
```

- In `.env`, replace both `change_me` with long random passwords.
- In `workers/cv-worker/.env`, set `S3_SECRET_KEY` to the same value as in `.env`. In `DATABASE_URL`, replace `change_me` with `hemo_dev_password`, the local database password from `docker-compose.yml`.

**2. Database and storage:**

```powershell
docker compose up -d
```

This also creates the tables, the image bucket and a storage user that can only reach that bucket.

**3. Storage login for the API.** Use the `S3_SECRET_KEY` from `.env`. It is saved in your Windows profile, not in the repository.

```powershell
dotnet user-secrets set "ImageStorage:AccessKey" "hemocluster-app" --project src/HemoCluster.Api
dotnet user-secrets set "ImageStorage:SecretKey" "<S3_SECRET_KEY>" --project src/HemoCluster.Api
```

**4. First admin.** This asks for a password with at least 12 characters:

```powershell
dotnet run --project src/HemoCluster.Api -- set-user admin Admin
```

**5. Start the three programs, each in its own terminal:**

```powershell
# API
dotnet run --project src/HemoCluster.Api
```

```powershell
# worker, the first two lines only once
py -3.12 -m venv workers/cv-worker/.venv
workers/cv-worker/.venv/Scripts/python.exe -m pip install -r workers/cv-worker/requirements.txt
workers/cv-worker/.venv/Scripts/python.exe workers/cv-worker/worker.py
```

```powershell
# web page, npm ci only once
cd web
npm ci
npm run dev
```

**6. Open <http://localhost:5173>** and sign in as `admin`. To upload an image you need its scale in µm per pixel. The images of the [BCCD dataset](https://github.com/Shenggan/BCCD_Dataset) work with about `0.083`.

**Updating an existing database:** `infra/init.sql` only runs when the database is created. After that, apply each new file of `infra/migrations/` in order:

```powershell
Get-Content -Raw infra/migrations/006_auth_and_sign_off.sql | docker exec -i hemocluster-db psql -U hemo -d hemocluster -v ON_ERROR_STOP=1
```

## Accounts and roles

Anyone who can open the page can create an account, and every new account is a `Viewer`. A role sent with the sign-up is ignored. An admin changes roles in the "Users" window, and the change applies to the next request. Nobody can change their own role.

| | Viewer | Reviewer | Admin |
|---|---|---|---|
| See slides, cells and similar cells | yes | yes | yes |
| Upload, reclassify, undo | | yes | yes |
| Download the PDF report and training data | | yes | yes |
| Sign off slides, change roles | | | yes |

The login is a cookie that scripts cannot read and that lasts 8 hours. `dotnet run --project src/HemoCluster.Api -- disable-user <name>` blocks an account at once.

Requests that cost a lot are limited, and a refused one gets `429` with the seconds to wait. Polling, status and images have no limit, so open tabs never run into one.

| Limit | At once | Then one more every | Counted per |
|---|---|---|---|
| Sign in | 10 | 6 seconds | IP address |
| Create account | 5 | 2 minutes | IP address |
| Upload | 20 | 3 seconds | user |
| Similar cells | 60 | 0.5 seconds | user |
| PDF and training data together | 5 | 12 seconds | user |

## What it guarantees

- **Repeated uploads:** the same image at the same scale in the same slide returns the existing field and starts no second job, even when both arrive at the same moment. If the stored image was deleted, uploading it again restores it.
- **Reviews:** a batch is changed completely or not at all. If someone else changed a cell in the meantime, the answer is `409 Conflict` and nothing is overwritten.
- **Audit trail:** the app only ever adds entries. Undo restores the previous classes and adds its own entries instead of deleting the old ones.
- **Sign-off:** an admin signs the exact state they looked at, as a SHA-256 hash over the cells, their history and the image contents. After that, uploads, corrections and undo get `409 Conflict`. The integrity check calculates the hash again and shows whether anything was changed behind the app's back.
- **Exports:** the PDF report has the counts, the corrections next to the original predictions, and the signature. The training data is a JSONL file with only the cells a person reviewed, optionally only from signed slides. Embeddings are never part of an answer or export.

**Correcting a cell:** the model called this eosinophil a neutrophil. The similar cells below it can be corrected in the same step.

![An eosinophil selected in the field, with the new class chosen but not applied yet](docs/images/reclassify.jpg)

**Signing off and the PDF report** of the same slide:

| Sign-off | PDF report |
|---|---|
| ![The sign-off dialog, saying how many cells were reviewed](docs/images/sign-off.jpg) | ![The PDF report with the signature, the counts and both corrections](docs/images/report.png) |

## Tests

```powershell
dotnet test
```

Docker Desktop has to be running. The integration tests start their own PostgreSQL and MinIO from the same images as `docker-compose.yml`, run the real API against them and remove everything afterwards. They never touch your data. The worker is not started: its results are replaced by clearly named test cells that exist only in the test database.

The web page and the worker have their own small tests:

```powershell
cd web; npm test
```

```powershell
workers/cv-worker/.venv/Scripts/python.exe -m unittest discover -s workers/cv-worker/tests
```

## Health and telemetry

| Address | Meaning |
|---|---|
| `http://localhost:5119/health/live` | The API is running |
| `http://localhost:5119/health/ready` | PostgreSQL and MinIO answer too. Otherwise `503` within about 3 seconds, naming which one is down |

The API can send OpenTelemetry traces and metrics. Nothing is collected or sent until `OTEL_EXPORTER_OTLP_ENDPOINT` is set in the terminal that starts the API. To look at them on your own computer (the first start downloads about 1 GB):

```powershell
docker compose --profile observability up -d
$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://127.0.0.1:4317"
dotnet run --project src/HemoCluster.Api
```

Then open Grafana on <http://localhost:3000>. The metric `hemocluster.operation.duration` has one series per operation and outcome, for example `upload` with `new`, `repeated` or `restored`. Metrics never contain IDs or names, and telemetry never contains passwords, cookies, connection strings or embeddings. `OTEL_SERVICE_NAME` changes the name `hemocluster-api`.

## Benchmark

[`benchmarks/hnsw/REPORT.md`](benchmarks/hnsw/REPORT.md) compares the exact search with the HNSW index: speed, recall, index size and build time. With 50,000 synthetic vectors, the top 24 took 542 ms with the exact search and 5.4 ms with the index (p50), which found 99.3% of the true nearest cells. With 10,000 vectors, Postgres still chose the exact search by itself, at 48 ms.

To measure on your own computer:

```powershell
workers/cv-worker/.venv/Scripts/python.exe benchmarks/hnsw/benchmark.py
```

It uses its own temporary schema and only reads the tables of the app. `--help` lists the options.

## Known limitations

- **Not a medical device.** The models learned from two small public datasets, [BCCD](https://github.com/Shenggan/BCCD_Dataset) and [PBC](https://data.mendeley.com/datasets/snkd93bnjr/1). Other microscopes, stains or diseases can give wrong results.
- **The hemogram** counts the cells found in the uploaded fields. It is not a full blood count.
- **Without MinIO**, images and uploads fail with `503` after about 5 seconds. Everything else keeps working.
- **A deleted image** comes back only when someone uploads the same file again. Nothing restores it automatically.
- **`pgsty/minio`** is a community build, because the official image is no longer published. Its version is pinned, so security updates have to be applied by hand in `docker-compose.yml`.
- **Polling** shows changes up to 3 seconds late and asks even when nothing happened.
- **Open sign-up** lets anyone who can reach the page see all slides, and role changes are not part of the audit trail. Add approval of new accounts, HTTPS and an own database password before running this anywhere but on your own computer.
- **One API process:** the rate limits are kept in its memory, so they start again after a restart.
