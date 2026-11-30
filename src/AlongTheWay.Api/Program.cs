using AlongTheWay.Api.Persistence;
using AlongTheWay.Api.Services;
using AlongTheWay.Core.Superchargers;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var ingestionEnabled = !builder.Environment.IsEnvironment("Testing") &&
    builder.Configuration.GetValue("TeslaIngestion:Enabled", true);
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
    builder.Services.AddSingleton<ISuperchargerRepository, PostgresSuperchargerRepository>();

    builder.Services.AddHttpClient<ISuperchargerSource, TeslaSuperchargerClient>(client =>
    {
        client.BaseAddress = new Uri("https://www.tesla.com/");
        client.Timeout = TimeSpan.FromSeconds(30);
    });
    builder.Services.AddSingleton<SuperchargerIngestionService>();
    builder.Services.AddHostedService<DatabaseMigrationService>();
    builder.Services.AddHostedService<DailySuperchargerWorker>();
}

var app = builder.Build();

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithName("Health");

if (ingestionEnabled)
{
    app.MapGet("/api/superchargers", async (
        ISuperchargerRepository repository,
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
    {
        var snapshot = await repository.GetLatestSnapshotAsync(cancellationToken);
        if (snapshot is null)
        {
            return Results.Problem(
                title: "Supercharger data is not available yet.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var expectedCount = configuration.GetValue("TeslaIngestion:ExpectedStationCount", 34);
        return Results.Ok(new
        {
            snapshot.FetchedAtUtc,
            expectedStationCount = expectedCount,
            actualStationCount = snapshot.StationCount,
            matchesExpectedCount = snapshot.StationCount == expectedCount,
            stations = snapshot.Stations
        });
    })
    .WithName("GetSuperchargers");
}

app.Run();

public partial class Program
{
}
