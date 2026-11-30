# Along The Way

ASP.NET Core backend for Along The Way. HTTP hosting and provider/database adapters live in `AlongTheWay.Api`; provider-independent station models and ingestion orchestration live in `AlongTheWay.Core`.

## Requirements

- .NET 8 SDK
- Docker with Docker Compose (for local PostgreSQL)

## Local development

Start a local PostgreSQL instance. Set the password in your shell; Compose requires it and does not store it in tracked configuration:

```powershell
$env:POSTGRES_PASSWORD = Read-Host "Local PostgreSQL password"
docker compose up -d postgres
```

Configure the connection string in .NET User Secrets (local to this machine and not committed):

```powershell
dotnet user-secrets set "ConnectionStrings:Postgres" "Host=localhost;Port=5432;Database=alongtheway;Username=alongtheway;Password=<the same local password>" --project src\AlongTheWay.Api
```

Run the API in Development. On startup it applies pending SQL migrations and performs an initial Tesla data fetch; subsequent fetches run daily at 03:00 Europe/Istanbul time.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src\AlongTheWay.Api
```

The API is available at `/health`; current active data is at `/api/superchargers`. In Development, Swagger UI is at `/swagger`, with the OpenAPI document at `/swagger/v1/swagger.json`. The station response includes its fetch time, actual count, and a comparison with the expected count of 34.

The expected count is an operational sanity check only: all successfully parsed active locations are stored even when the count differs. HTTP errors, malformed JSON, unknown station/status records, and partial/invalid active records fail that sync without replacing the latest snapshot; failures are logged and retried after 6 hours. A valid response with zero active stations is stored as a zero-count snapshot.

Tesla's `country=TR` request may still return global locations. A station is considered active only when its `supercharger_function.project_status` and `site_status` are both `Open`/`open`. Turkey membership is checked using the bundled Natural Earth 1:10m Turkey boundary geometry against each Supercharger's actual coordinates. A point up to 1 km outside that outline is accepted only when Tesla's location name explicitly ends in `TR`, `Turkey`, `Turkiye`, or `Türkiye`, to allow minor coordinate/boundary offsets without admitting nearby countries. A location with `show_on_find_us=0` is still included when its project and site statuses are open. The compact test fixture was derived from the supplied response; the full response is not stored in the repository.

## Secrets and deployment

`appsettings.json` contains only non-sensitive defaults. Keep passwords and API credentials out of tracked files. Use .NET User Secrets for development; set `ConnectionStrings__Postgres` from the deployment platform's secret manager in production. Local `appsettings.*.json` overrides and `.env` files are ignored by Git.

The worker runs inside the API process. Deploy exactly one API instance unless a distributed scheduler/lock is added; multiple instances would each fetch daily. Configure `TeslaIngestion:TimeZoneId`, `TeslaIngestion:DailyRunAtLocalTime`, and `TeslaIngestion:RetryDelayMinutes` through environment variables if needed. PostgreSQL schema changes are versioned in `src/AlongTheWay.Api/Persistence/Migrations` and applied once at startup.

## Test

```sh
dotnet test AlongTheWay.sln
```

Tests use fixture Tesla responses and fake HTTP/repository implementations; they do not call Tesla or require PostgreSQL. The Turkey outline is from [Natural Earth](https://github.com/nvkelso/natural-earth-vector). To run the 34-station parser test against a locally saved full response without adding it to the repository, set `ALONGTHEWAY_TESLA_FULL_RESPONSE` to that file path before running the test suite.
