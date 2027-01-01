# Along The Way

ASP.NET Core backend for Along The Way. HTTP hosting and provider/database adapters live in `AlongTheWay.Api`; provider-independent station models and ingestion orchestration live in `AlongTheWay.Core`.

## Requirements

- .NET 8 SDK
- Docker with Docker Compose (for local PostgreSQL)
- Node.js 20+ with npm (for the web map)

## Local development

Start a local PostgreSQL instance. Set the password in your shell (or ignored `.env` file); Compose requires it and does not store it in tracked configuration:

```powershell
$env:POSTGRES_PASSWORD = Read-Host "Local PostgreSQL password"
docker compose up -d postgres
```

Configure the connection string in .NET User Secrets (local to this machine and not committed):

```powershell
dotnet user-secrets set "ConnectionStrings:Postgres" "Host=localhost;Port=5433;Database=alongtheway;Username=alongtheway;Password=<the same local password>" --project src\AlongTheWay.Api
```

Run the API in Development. On startup it applies pending SQL migrations and performs an initial Tesla data fetch; subsequent fetches run daily at 03:00 Europe/Istanbul time.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src\AlongTheWay.Api --urls http://127.0.0.1:5080
Invoke-RestMethod http://127.0.0.1:5080/health
Invoke-RestMethod http://127.0.0.1:5080/api/stations/tesla
Invoke-RestMethod http://127.0.0.1:5080/api/stations/tesla/status
```

The API is available at `/health`; Tesla's current data is at `/api/stations/tesla` (the compatibility endpoint `/api/superchargers` is also available). Per-source ingestion status is at `/api/stations/tesla/status` and reports the last attempt/success, state, last successful count, and safe error type/HTTP status. In Development, Swagger UI is at `/swagger`, with the OpenAPI document at `/swagger/v1/swagger.json`. Station responses include fetch time, count, normalized fields, external IDs, and source metadata. If Tesla blocks a fetch, the API still starts and keeps the last successful snapshot; a new database without a successful sync returns HTTP 503 for station data.

## Web map

The standalone React/Vite application reads persisted station records from the API; it does not bundle fixture data. In a second terminal, with the API running at `http://127.0.0.1:5080`:

```powershell
Set-Location web
npm install
npm run dev
```

Open `http://127.0.0.1:5173`. Vite proxies `/api` and `/health` to the local API, so no CORS setup is needed. The map uses Leaflet and OpenStreetMap tiles (with attribution), needs no map API key, and includes station markers, search, a selectable station list, load/error/empty states, snapshot counts, and source status. If Tesla returns an error, the map continues showing the last saved database snapshot.

## Station sources

`IStationSource` is the provider adapter contract. Implementations can fetch from HTTP APIs or scrape/parse provider websites and return normalized `StationRecord` values. Register each adapter in the API and configure its independent schedule under `StationIngestion:Sources:<source-id>` in `appsettings.json` or environment configuration. A source may configure `Enabled`, `ExpectedStationCount`, `DailyRunAtLocalTime`, `TimeZoneId`, and `RetryDelayMinutes`; expected counts are warnings, never import limits.

PostgreSQL stores source-keyed snapshots and stations. Station identity is `(source_id, external_id)` and is upserted, while source-specific IDs and raw provider data are retained in JSONB. City and district remain null unless the source supplies them. The Tesla response currently supplies neither as distinct fields, so the adapter does not infer them from display names. Database migrations preserve the original Tesla snapshot tables and copy their existing data into the generic schema.

HTTP errors, malformed JSON, unknown station/status records, and partial/invalid active records fail that sync without replacing the latest snapshot; failures are logged and retried after the configured delay. A valid response with zero active stations is stored as a zero-count snapshot.

Tesla's `get-locations` URL was discovered through browser network inspection and is not documented as an official API; treat it as a best-effort, Tesla-specific source contract that can change or deny requests. Do not bypass access controls. Tesla's `country=TR` request may still return global locations. A station is considered active only when its `supercharger_function.project_status` and `site_status` are both `Open`/`open`. Turkey membership is checked using the bundled Natural Earth 1:10m Turkey boundary geometry against each Supercharger's actual coordinates. A point up to 1 km outside that outline is accepted only when Tesla's location name explicitly ends in `TR`, `Turkey`, `Turkiye`, or `Türkiye`, to allow minor coordinate/boundary offsets without admitting nearby countries. A location with `show_on_find_us=0` is still included when its project and site statuses are open. The compact test fixture was derived from the supplied response; the full response is not stored in the repository.

## Secrets and deployment

`appsettings.json` contains only non-sensitive defaults. Keep passwords and API credentials out of tracked files. Use .NET User Secrets for development; set `ConnectionStrings__Postgres` from the deployment platform's secret manager in production. Local `appsettings.*.json` overrides and `.env` files are ignored by Git.

The workers run inside the API process. Deploy exactly one API instance unless a distributed scheduler/lock is added; multiple instances would each fetch daily. For example, override Tesla timing with `StationIngestion__Sources__tesla__TimeZoneId`, `StationIngestion__Sources__tesla__DailyRunAtLocalTime`, and `StationIngestion__Sources__tesla__RetryDelayMinutes`. PostgreSQL schema changes are versioned in `src/AlongTheWay.Api/Persistence/Migrations` and applied once at startup.

## Test

```sh
dotnet test AlongTheWay.sln
```

Most tests use the compact fixture and fake HTTP/repository implementations; they do not call Tesla or require PostgreSQL. The optional PostgreSQL integration test imports the full supplied response and verifies the 34 rows and repeat upsert. Set `ALONGTHEWAY_TEST_POSTGRES` to a test database connection string and `ALONGTHEWAY_TESLA_FULL_RESPONSE` to the local JSON path before running that test. The full response is not stored in the repository. The Turkey outline is from [Natural Earth](https://github.com/nvkelso/natural-earth-vector).
