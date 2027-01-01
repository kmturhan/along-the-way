namespace AlongTheWay.Core.Superchargers;

public interface IStationSource
{
    string SourceId { get; }

    Task<IReadOnlyList<StationRecord>> FetchActiveAsync(CancellationToken cancellationToken);
}
