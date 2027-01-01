using AlongTheWay.Api.Persistence;
using AlongTheWay.Core.Superchargers;
using Npgsql;
using Xunit;

namespace AlongTheWay.Api.Tests;

public sealed class PostgresStationRepositoryTests
{
    [PostgresFact]
    public async Task Tesla_fixture_is_saved_and_upserted_in_PostgreSQL()
    {
        var connectionString = Environment.GetEnvironmentVariable("ALONGTHEWAY_TEST_POSTGRES")!;
        var responsePath = Environment.GetEnvironmentVariable("ALONGTHEWAY_TESLA_FULL_RESPONSE");
        Assert.False(string.IsNullOrWhiteSpace(responsePath));
        var stations = TeslaLocationsParser.ParseStations(File.ReadAllText(responsePath!));

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await new DatabaseMigrationService(dataSource).StartAsync(CancellationToken.None);
        var repository = new PostgresStationRepository(dataSource);
        var first = await repository.SaveSnapshotAsync(
            "tesla",
            stations,
            DateTimeOffset.UtcNow,
            CancellationToken.None);
        var second = await repository.SaveSnapshotAsync(
            "tesla",
            stations,
            DateTimeOffset.UtcNow.AddSeconds(1),
            CancellationToken.None);

        var latest = await repository.GetLatestSnapshotAsync("tesla", CancellationToken.None);
        Assert.Equal(34, first.StationCount);
        Assert.Equal(34, second.StationCount);
        Assert.NotNull(latest);
        Assert.Equal(second.Id, latest.Id);
        Assert.Equal(34, latest.Stations.Count);
        Assert.Equal(stations.Select(station => station.ExternalId).Order(),
            latest.Stations.Select(station => station.ExternalId).Order());
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALONGTHEWAY_TEST_POSTGRES")))
            {
                Skip = "Set ALONGTHEWAY_TEST_POSTGRES to run PostgreSQL integration tests.";
            }
        }
    }
}
