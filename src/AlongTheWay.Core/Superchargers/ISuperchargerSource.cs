namespace AlongTheWay.Core.Superchargers;

public interface ISuperchargerSource
{
    Task<IReadOnlyList<Supercharger>> FetchActiveAsync(CancellationToken cancellationToken);
}
