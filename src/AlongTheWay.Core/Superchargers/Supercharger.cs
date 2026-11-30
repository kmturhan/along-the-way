namespace AlongTheWay.Core.Superchargers;

public sealed record Supercharger(
    string ProviderId,
    string Name,
    string? Address,
    decimal Latitude,
    decimal Longitude);

public sealed record SuperchargerSnapshot(
    Guid Id,
    DateTimeOffset FetchedAtUtc,
    int StationCount,
    IReadOnlyList<Supercharger> Stations);

public sealed record SuperchargerIngestionResult(
    SuperchargerSnapshot Snapshot,
    int ExpectedStationCount)
{
    public bool MatchesExpectedCount => Snapshot.StationCount == ExpectedStationCount;
}
