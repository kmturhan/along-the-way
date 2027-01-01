using System.Net;
using System.Text.Json;
using AlongTheWay.Core.Superchargers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlongTheWay.Api.Tests;

public sealed class StationEndpointTests
{
    [Fact]
    public async Task Stations_endpoint_returns_normalized_snapshot_data()
    {
        var station = new StationRecord(
            "tesla",
            "site-1",
            "Tesla",
            null,
            null,
            39.9m,
            32.8m,
            "Tesla Supercharger",
            "Ankara",
            new Dictionary<string, string?> { ["tesla_uuid"] = "site-1" },
            """{"site_status":"open"}""");
        var repository = new StubStationRepository(new StationSnapshot(
            "tesla",
            Guid.NewGuid(),
            DateTimeOffset.Parse("2026-12-01T00:00:00Z"),
            1,
            [station]),
            new StationSourceStatus(
                "tesla",
                "failed",
                DateTimeOffset.Parse("2026-12-01T00:01:00Z"),
                DateTimeOffset.Parse("2026-12-01T00:00:00Z"),
                1,
                "HttpRequestException",
                403));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services => services.AddSingleton<IStationRepository>(repository));
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/stations/tesla");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal("tesla", root.GetProperty("sourceId").GetString());
        Assert.Equal(1, root.GetProperty("actualStationCount").GetInt32());
        Assert.Equal(34, root.GetProperty("expectedStationCount").GetInt32());
        var resultStation = Assert.Single(root.GetProperty("stations").EnumerateArray());
        Assert.Equal("Ankara", resultStation.GetProperty("displayName").GetString());
        Assert.Equal("Tesla", resultStation.GetProperty("operatorName").GetString());
        Assert.Equal(JsonValueKind.Null, resultStation.GetProperty("city").ValueKind);
        Assert.Equal("open", resultStation.GetProperty("providerMetadata").GetProperty("site_status").GetString());

        using var statusResponse = await client.GetAsync("/api/stations/tesla/status");
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        using var statusBody = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        Assert.Equal("failed", statusBody.RootElement.GetProperty("state").GetString());
        Assert.Equal(403, statusBody.RootElement.GetProperty("lastHttpStatusCode").GetInt32());
        Assert.Equal(1, statusBody.RootElement.GetProperty("lastStationCount").GetInt32());
    }

    private sealed class StubStationRepository(
        StationSnapshot snapshot,
        StationSourceStatus sourceStatus) : IStationRepository
    {
        public Task<StationSnapshot> SaveSnapshotAsync(
            string sourceId,
            IReadOnlyList<StationRecord> stations,
            DateTimeOffset fetchedAtUtc,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StationSnapshot?> GetLatestSnapshotAsync(
            string sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<StationSnapshot?>(sourceId == snapshot.SourceId ? snapshot : null);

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
            Task.FromResult<StationSourceStatus?>(sourceId == sourceStatus.SourceId ? sourceStatus : null);
    }
}
