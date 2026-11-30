namespace AlongTheWay.Core.Superchargers;

public sealed class SuperchargerIngestionService(
    ISuperchargerSource source,
    ISuperchargerRepository repository)
{
    public async Task<SuperchargerIngestionResult> RunAsync(
        int expectedStationCount,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken)
    {
        if (expectedStationCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedStationCount));
        }

        var stations = await source.FetchActiveAsync(cancellationToken);
        var snapshot = await repository.SaveSnapshotAsync(stations, fetchedAtUtc, cancellationToken);

        return new SuperchargerIngestionResult(snapshot, expectedStationCount);
    }
}
