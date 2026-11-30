namespace AlongTheWay.Core.Superchargers;

public interface ISuperchargerRepository
{
    Task<SuperchargerSnapshot> SaveSnapshotAsync(
        IReadOnlyList<Supercharger> stations,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken);

    Task<SuperchargerSnapshot?> GetLatestSnapshotAsync(CancellationToken cancellationToken);
}
