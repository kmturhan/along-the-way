using AlongTheWay.Api.Persistence;
using AlongTheWay.Api.Services;
using AlongTheWay.Core.Superchargers;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var ingestionEnabled = !builder.Environment.IsEnvironment("Testing") &&
    builder.Configuration.GetValue("StationIngestion:Enabled", true);
var connectionString = builder.Configuration.GetConnectionString("Postgres");
if (ingestionEnabled && string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "PostgreSQL connection string is required. Set ConnectionStrings:Postgres via User Secrets or ConnectionStrings__Postgres.");
}

if (ingestionEnabled)
{
    var requiredConnectionString = connectionString
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required.");
    builder.Services.AddSingleton(NpgsqlDataSource.Create(requiredConnectionString));
    builder.Services.AddSingleton<IStationRepository, PostgresStationRepository>();

    builder.Services.AddHttpClient<TeslaSuperchargerClient>(client =>
    {
        client.BaseAddress = new Uri("https://www.tesla.com/");
        client.Timeout = TimeSpan.FromSeconds(30);
    });
    builder.Services.AddTransient<IStationSource>(services =>
        services.GetRequiredService<TeslaSuperchargerClient>());
    builder.Services.AddHostedService<DatabaseMigrationService>();
    builder.Services.AddHostedService<DailyStationIngestionWorker>();
}

var app = builder.Build();

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithName("Health");

if (ingestionEnabled || app.Environment.IsEnvironment("Testing"))
{
    app.MapGet("/api/stations/{sourceId}/status", async (
        string sourceId,
        [FromServices] IStationRepository repository,
        CancellationToken cancellationToken) =>
    {
        var status = await repository.GetSourceStatusAsync(sourceId, cancellationToken);
        return status is null
            ? Results.NotFound(new { title = $"No ingestion status is available for source '{sourceId}'." })
            : Results.Ok(status);
    })
    .WithName("GetStationSourceStatus");

    app.MapGet("/api/stations/{sourceId}", async (
        string sourceId,
        [FromServices] IStationRepository repository,
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
    {
        var snapshot = await repository.GetLatestSnapshotAsync(sourceId, cancellationToken);
        if (snapshot is null)
        {
            return Results.Problem(
                title: $"Station data for source '{sourceId}' is not available yet.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var sourceSection = configuration.GetSection($"StationIngestion:Sources:{sourceId}");
        var expectedCount = sourceSection.GetValue<int?>("ExpectedStationCount");
        return Results.Ok(new
        {
            snapshot.SourceId,
            snapshot.FetchedAtUtc,
            expectedStationCount = expectedCount,
            actualStationCount = snapshot.StationCount,
            matchesExpectedCount = expectedCount is null ? (bool?)null : snapshot.StationCount == expectedCount,
            stations = snapshot.Stations.Select(station => new
            {
                station.SourceId,
                station.ExternalId,
                station.OperatorName,
                station.City,
                station.District,
                station.Latitude,
                station.Longitude,
                station.ProviderName,
                station.DisplayName,
                station.ExternalIds,
                providerMetadata = ParseMetadata(station.ProviderMetadataJson)
            })
        });
    })
    .WithName("GetStationsBySource");

    app.MapGet("/api/superchargers", async (
        [FromServices] IStationRepository repository,
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
    {
        var snapshot = await repository.GetLatestSnapshotAsync("tesla", cancellationToken);
        if (snapshot is null)
        {
            return Results.Problem(
                title: "Supercharger data is not available yet.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var expectedCount = configuration.GetValue<int?>(
            "StationIngestion:Sources:tesla:ExpectedStationCount");
        return Results.Ok(new
        {
            snapshot.FetchedAtUtc,
            expectedStationCount = expectedCount,
            actualStationCount = snapshot.StationCount,
            matchesExpectedCount = expectedCount is null ? (bool?)null : snapshot.StationCount == expectedCount,
            stations = snapshot.Stations.Select(station => new
            {
                providerId = station.ExternalId,
                name = station.DisplayName,
                address = station.City is null && station.District is null
                    ? null
                    : string.Join(", ", new[] { station.District, station.City }.Where(value => value is not null)),
                station.Latitude,
                station.Longitude
            })
        });
    })
    .WithName("GetSuperchargers");
}

app.Run();

static System.Text.Json.JsonElement ParseMetadata(string json)
{
    using var document = System.Text.Json.JsonDocument.Parse(json);
    return document.RootElement.Clone();
}

public partial class Program
{
}
