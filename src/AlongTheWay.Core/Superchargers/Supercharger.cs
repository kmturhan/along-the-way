namespace AlongTheWay.Core.Superchargers;

public sealed record Supercharger(
    string ProviderId,
    string Name,
    string? Address,
    decimal Latitude,
    decimal Longitude);
