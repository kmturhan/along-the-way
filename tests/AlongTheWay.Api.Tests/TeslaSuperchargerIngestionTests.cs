using System.Net;
using AlongTheWay.Api.Persistence;
using AlongTheWay.Api.Services;
using AlongTheWay.Core.Superchargers;
using Xunit;

namespace AlongTheWay.Api.Tests;

public sealed class TeslaSuperchargerIngestionTests
{
    [Fact]
    public void Initial_database_migration_is_embedded_in_the_api()
    {
        var resources = typeof(DatabaseMigrationService).Assembly.GetManifestResourceNames();

        Assert.Contains(
            "AlongTheWay.Api.Persistence.Migrations.001_initial_superchargers.sql",
            resources);
    }

    [Fact]
    public void Parser_returns_only_active_superchargers()
    {
        const string payload = """
            {
              "results": [
                {
                  "id": 101,
                  "type": "Supercharger",
                  "name": "Ankara",
                  "status": "OPEN",
                  "location": { "lat": 39.9, "lng": 32.8 },
                  "address": { "city": "Ankara", "country": "TR" }
                },
                {
                  "id": "closed-site",
                  "category": "Tesla Supercharger",
                  "name": "Closed site",
                  "isActive": false,
                  "location": { "latitude": 40.0, "longitude": 33.0 }
                },
                {
                  "id": "service-center",
                  "type": "Service Center",
                  "name": "Service center",
                  "status": "OPEN",
                  "location": { "lat": 39.0, "lng": 32.0 }
                }
              ]
            }
            """;

        var stations = TeslaLocationsParser.Parse(payload);

        var station = Assert.Single(stations);
        Assert.Equal("101", station.ProviderId);
        Assert.Equal("Ankara", station.Name);
        Assert.Equal("Ankara, TR", station.Address);
        Assert.Equal(39.9m, station.Latitude);
        Assert.Equal(32.8m, station.Longitude);
    }

    [Fact]
    public void Parser_rejects_unrecognized_station_status_instead_of_silently_syncing()
    {
        const string payload = """
            {
              "locations": [{
                "id": "site-1",
                "type": "Supercharger",
                "name": "Test",
                "status": "OPENING_SOON",
                "location": { "lat": 39.9, "lng": 32.8 }
              }]
            }
            """;

        Assert.Throws<InvalidDataException>(() => TeslaLocationsParser.Parse(payload));
    }

    [Fact]
    public async Task Client_surfaces_upstream_http_errors()
    {
        using var client = new HttpClient(new StubHttpMessageHandler(
            _ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        client.BaseAddress = new Uri("https://www.tesla.com/");
        var source = new TeslaSuperchargerClient(client);

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => source.FetchActiveAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }

    [Fact]
    public async Task Client_requests_the_configured_Turkey_supercharger_endpoint()
    {
        using var client = new HttpClient(new StubHttpMessageHandler(request =>
        {
            Assert.Equal(
                "/api/findus/get-locations?country=TR&view=map",
                request.RequestUri?.PathAndQuery);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"results":[{"id":"site-1","type":"Supercharger","name":"Ankara","status":"OPEN","location":{"lat":39.9,"lng":32.8}}]}""")
            };
        }))
        {
            BaseAddress = new Uri("https://www.tesla.com/")
        };
        var source = new TeslaSuperchargerClient(client);

        var stations = await source.FetchActiveAsync(CancellationToken.None);

        Assert.Equal("site-1", Assert.Single(stations).ProviderId);
    }

    [Fact]
    public async Task Ingestion_persists_all_parsed_stations_when_expected_count_differs()
    {
        var stations = new[]
        {
            new Supercharger("site-1", "Ankara", null, 39.9m, 32.8m),
            new Supercharger("site-2", "Istanbul", null, 41.0m, 29.0m)
        };
        var source = new StubSuperchargerSource(stations);
        var repository = new StubSuperchargerRepository();
        var ingestion = new SuperchargerIngestionService(source, repository);
        var fetchedAt = DateTimeOffset.Parse("2026-11-30T00:00:00Z");

        var result = await ingestion.RunAsync(34, fetchedAt, CancellationToken.None);

        Assert.False(result.MatchesExpectedCount);
        Assert.Equal(2, result.Snapshot.StationCount);
        Assert.Equal(stations, repository.SavedStations);
        Assert.Equal(fetchedAt, repository.SavedAt);
    }

    private sealed class StubSuperchargerSource(IReadOnlyList<Supercharger> stations) : ISuperchargerSource
    {
        public Task<IReadOnlyList<Supercharger>> FetchActiveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(stations);
    }

    private sealed class StubSuperchargerRepository : ISuperchargerRepository
    {
        public IReadOnlyList<Supercharger>? SavedStations { get; private set; }
        public DateTimeOffset? SavedAt { get; private set; }

        public Task<SuperchargerSnapshot> SaveSnapshotAsync(
            IReadOnlyList<Supercharger> stations,
            DateTimeOffset fetchedAtUtc,
            CancellationToken cancellationToken)
        {
            SavedStations = stations;
            SavedAt = fetchedAtUtc;
            return Task.FromResult(new SuperchargerSnapshot(
                Guid.NewGuid(),
                fetchedAtUtc,
                stations.Count,
                stations));
        }

        public Task<SuperchargerSnapshot?> GetLatestSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SuperchargerSnapshot?>(null);
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }
}
