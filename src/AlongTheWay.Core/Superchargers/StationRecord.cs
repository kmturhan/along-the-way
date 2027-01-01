namespace AlongTheWay.Core.Superchargers;

public sealed record StationRecord(
    string SourceId,
    string ExternalId,
    string OperatorName,
    string? City,
    string? District,
    decimal Latitude,
    decimal Longitude,
    string? ProviderName,
    string DisplayName,
    IReadOnlyDictionary<string, string?> ExternalIds,
    string ProviderMetadataJson);

public sealed record StationSnapshot(
    string SourceId,
    Guid Id,
    DateTimeOffset FetchedAtUtc,
    int StationCount,
    IReadOnlyList<StationRecord> Stations);

public sealed record StationIngestionResult(StationSnapshot Snapshot, int? ExpectedCount)
{
    public bool? MatchesExpectedCount =>
        ExpectedCount is null ? null : Snapshot.StationCount == ExpectedCount;
}

public sealed record StationSourceStatus(
    string SourceId,
    string State,
    DateTimeOffset? LastAttemptUtc,
    DateTimeOffset? LastSuccessUtc,
    int? LastStationCount,
    string? LastErrorType,
    int? LastHttpStatusCode);
