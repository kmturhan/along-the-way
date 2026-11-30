# Along The Way

Initial ASP.NET Core backend foundation. The API project owns HTTP endpoints and hosting; portable domain and application code belongs in `AlongTheWay.Core`, which has no ASP.NET dependency. No route-planning behavior or external data providers are included yet.

## Requirements

- .NET 8 SDK

## Run

From the repository root:

```sh
dotnet run --project src/AlongTheWay.Api
```

The health endpoint is available at `/health`. In the Development environment, Swagger UI is available at `/swagger`, and the OpenAPI document is at `/swagger/v1/swagger.json`.

## Test

```sh
dotnet test AlongTheWay.sln
```
