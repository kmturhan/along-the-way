using System.Net;
using System.Text.Json;
using AlongTheWay.Api.Persistence;
using AlongTheWay.Api.Services;
using AlongTheWay.Core.Superchargers;
using Xunit;

namespace AlongTheWay.Api.Tests;

public sealed class TeslaSuperchargerIngestionTests
{
    [Fact]
    public void Generic_migrations_are_embedded_in_the_api()
    {
        var resources = typeof(DatabaseMigrationService).Assembly.GetManifestResourceNames();

        Assert.Contains(
            "AlongTheWay.Api.Persistence.Migrations.001_initial_superchargers.sql",
            resources);
        Assert.Contains(
            "AlongTheWay.Api.Persistence.Migrations.002_generic_station_ingestion.sql",
            resources);
        Assert.Contains(
            "AlongTheWay.Api.Persistence.Migrations.003_station_source_status.sql",
            resources);
    }

    [Fact]
    public void Parser_returns_all_active_Turkey_stations_with_provider_metadata()
    {
        var fullResponsePath = Environment.GetEnvironmentVariable("ALONGTHEWAY_TESLA_FULL_RESPONSE");
        var fixturePath = string.IsNullOrWhiteSpace(fullResponsePath)
            ? Path.Combine(AppContext.BaseDirectory, "Fixtures", "tesla-locations-response.json")
            : fullResponsePath;
        var payload = File.ReadAllText(fixturePath);

        var stations = TeslaLocationsParser.ParseStations(payload);

        Assert.Equal(34, stations.Count);
        var station = Assert.Single(stations, value => value.ExternalId == "13179509");
        Assert.Equal("tesla", station.SourceId);
        Assert.Equal("Tesla", station.OperatorName);
        Assert.Equal("Tesla Supercharger", station.ProviderName);
        Assert.Null(station.City);
        Assert.Null(station.District);
        Assert.Equal("13179509", station.ExternalIds["tesla_uuid"]);
        using var metadata = JsonDocument.Parse(station.ProviderMetadataJson);
        Assert.Equal("open", metadata.RootElement
            .GetProperty("supercharger_function")
            .GetProperty("site_status")
            .GetString());
        Assert.DoesNotContain(stations, value => value.ExternalId == "test-georgia-outside-turkey");
        Assert.DoesNotContain(stations, value => value.ExternalId == "test-coming-soon-turkey");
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

        Assert.Throws<InvalidDataException>(() => TeslaLocationsParser.ParseStations(payload));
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
        Assert.Equal("tesla", source.SourceId);
    }

    [Fact]
    public async Task Client_requests_Tesla_endpoint_and_normalizes_the_record()
    {
        using var client = new HttpClient(new StubHttpMessageHandler(request =>
        {
            Assert.Equal(
                "/api/findus/get-locations?country=TR&view=map",
                request.RequestUri?.PathAndQuery);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"success":true,"data":[{"uuid":"site-1","latitude":39.9,"longitude":32.8,"location_url_slug":"ankara-1","supercharger_function":{"actual_latitude":"39.9","actual_longitude":"32.8","project_status":"Open","site_status":"open","coming_soon_name":"Ankara"}}]}}""")
            };
        }))
        {
            BaseAddress = new Uri("https://www.tesla.com/")
        };
        var source = new TeslaSuperchargerClient(client);

        var station = Assert.Single(await source.FetchActiveAsync(CancellationToken.None));

        Assert.Equal("site-1", station.ExternalId);
        Assert.Equal("Ankara", station.DisplayName);
        Assert.Equal("ankara-1", station.ExternalIds["tesla_location_slug"]);
        Assert.Equal(39.9m, station.Latitude);
    }

    [Fact]
    public async Task Ingestion_persists_all_records_when_expected_count_differs()
    {
        var stations = new[]
        {
            CreateStation("site-1", "Ankara"),
            CreateStation("site-2", "Istanbul")
        };
        var source = new StubStationSource(stations);
        var repository = new StubStationRepository();
        var ingestion = new StationIngestionService(source, repository);
        var fetchedAt = DateTimeOffset.Parse("2026-11-30T00:00:00Z");

        var result = await ingestion.RunAsync(34, fetchedAt, CancellationToken.None);

        Assert.False(result.MatchesExpectedCount);
        Assert.Equal("tesla", repository.SavedSourceId);
        Assert.Equal(stations, repository.SavedStations);
        Assert.Equal(fetchedAt, repository.SavedAt);
    }

    [Fact]
    public async Task Failed_source_fetch_does_not_write_a_new_snapshot()
    {
        var repository = new StubStationRepository();
        var source = new FailingStationSource();
        var ingestion = new StationIngestionService(source, repository);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => ingestion.RunAsync(34, DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Null(repository.SavedStations);
    }

    private static StationRecord CreateStation(string id, string name) =>
        new(
            "tesla",
            id,
            "Tesla",
            null,
            null,
            39.9m,
            32.8m,
            "Tesla Supercharger",
            name,
            new Dictionary<string, string?> { ["tesla_uuid"] = id },
            """{"site_status":"open"}""");

    private sealed class StubStationSource(IReadOnlyList<StationRecord> stations) : IStationSource
    {
        public string SourceId => "tesla";

        public Task<IReadOnlyList<StationRecord>> FetchActiveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(stations);
    }

    private sealed class StubStationRepository : IStationRepository
    {
        public string? SavedSourceId { get; private set; }
        public IReadOnlyList<StationRecord>? SavedStations { get; private set; }
        public DateTimeOffset? SavedAt { get; private set; }

        public Task<StationSnapshot> SaveSnapshotAsync(
            string sourceId,
            IReadOnlyList<StationRecord> stations,
            DateTimeOffset fetchedAtUtc,
            CancellationToken cancellationToken)
        {
            SavedSourceId = sourceId;
            SavedStations = stations;
            SavedAt = fetchedAtUtc;
            return Task.FromResult(new StationSnapshot(
                sourceId,
                Guid.NewGuid(),
                fetchedAtUtc,
                stations.Count,
                stations));
        }

        public Task<StationSnapshot?> GetLatestSnapshotAsync(
            string sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<StationSnapshot?>(null);

        public Task RecordSourceAttemptAsync(
            string sourceId,
            DateTimeOffset attemptedAtUtc,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task RecordSourceFailureAsync(
            string sourceId,
            DateTimeOffset attemptedAtUtc,
            string errorType,
            int? httpStatusCode,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<StationSourceStatus?> GetSourceStatusAsync(
            string sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<StationSourceStatus?>(null);
    }

    private sealed class FailingStationSource : IStationSource
    {
        public string SourceId => "tesla";

        public Task<IReadOnlyList<StationRecord>> FetchActiveAsync(CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<StationRecord>>(
                new HttpRequestException("Upstream request failed.", null, HttpStatusCode.Forbidden));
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
