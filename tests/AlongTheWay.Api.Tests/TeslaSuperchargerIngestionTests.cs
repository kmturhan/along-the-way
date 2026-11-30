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
    public void Parser_returns_all_34_active_Turkey_superchargers_and_excludes_other_countries()
    {
        var fullResponsePath = Environment.GetEnvironmentVariable("ALONGTHEWAY_TESLA_FULL_RESPONSE");
        var fixturePath = string.IsNullOrWhiteSpace(fullResponsePath)
            ? Path.Combine(AppContext.BaseDirectory, "Fixtures", "tesla-locations-response.json")
            : fullResponsePath;
        var payload = File.ReadAllText(fixturePath);

        var stations = TeslaLocationsParser.Parse(payload);

        Assert.Equal(34, stations.Count);
        Assert.Contains(stations, station => station.ProviderId == "13179509");
        Assert.Contains(stations, station => station.ProviderId == "13179821");
        Assert.Contains(stations, station => station.ProviderId == "13189898");
        Assert.DoesNotContain(stations, station => station.ProviderId == "test-georgia-outside-turkey");
        Assert.DoesNotContain(stations, station => station.ProviderId == "test-coming-soon-turkey");
    }

    [Fact]
    public void Parser_rejects_unrecognized_station_status_instead_of_silently_syncing()
    {
        const string payload = """
            {
              "data": {
                "success": true,
                "data": [{
                  "uuid": "site-1",
                  "supercharger_function": {
                    "project_status": "Opening Soon",
                    "site_status": "open"
                  }
                }]
              }
            }
            """;

        Assert.Throws<InvalidDataException>(() => TeslaLocationsParser.Parse(payload));
    }

    [Fact]
    public void Turkey_boundary_excludes_georgia_and_includes_anatolia_and_thrace()
    {
        Assert.True(TurkeyBoundary.Contains(41.066825, 29.017095));
        Assert.True(TurkeyBoundary.Contains(41.2, 26.4));
        Assert.False(TurkeyBoundary.Contains(41.715, 44.78));
        Assert.False(TurkeyBoundary.Contains(37.98, 23.72));
        Assert.False(TurkeyBoundary.Contains(40.988877, 27.577218));
        Assert.True(TurkeyBoundary.Contains(40.988877, 27.577218, "Tekirdag, Turkiye"));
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
                    """{"data":{"success":true,"data":[{"uuid":"site-1","latitude":39.9,"longitude":32.8,"supercharger_function":{"actual_latitude":"39.9","actual_longitude":"32.8","project_status":"Open","site_status":"open","coming_soon_name":"Ankara"}}]}}""")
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
