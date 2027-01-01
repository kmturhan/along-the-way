namespace AlongTheWay.Core.Superchargers;

public interface IStationRepository
{
    Task<StationSnapshot> SaveSnapshotAsync(
        string sourceId,
        IReadOnlyList<StationRecord> stations,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken);

    Task<StationSnapshot?> GetLatestSnapshotAsync(
        string sourceId,
        CancellationToken cancellationToken);

    Task RecordSourceAttemptAsync(
        string sourceId,
        DateTimeOffset attemptedAtUtc,
        CancellationToken cancellationToken);

    Task RecordSourceFailureAsync(
        string sourceId,
        DateTimeOffset attemptedAtUtc,
        string errorType,
        int? httpStatusCode,
        CancellationToken cancellationToken);

    Task<StationSourceStatus?> GetSourceStatusAsync(
        string sourceId,
        CancellationToken cancellationToken);
}
