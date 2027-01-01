namespace AlongTheWay.Core.Superchargers;

public sealed class StationIngestionService(
    IStationSource source,
    IStationRepository repository)
{
    public async Task<StationIngestionResult> RunAsync(
        int? expectedCount,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken)
    {
        if (expectedCount is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedCount));
        }

        var stations = await source.FetchActiveAsync(cancellationToken);
        var snapshot = await repository.SaveSnapshotAsync(
            source.SourceId,
            stations,
            fetchedAtUtc,
            cancellationToken);

        return new StationIngestionResult(snapshot, expectedCount);
    }
}
