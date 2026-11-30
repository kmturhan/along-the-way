using System.Reflection;
using System.Text.Json;

namespace AlongTheWay.Core.Superchargers;

public static class TurkeyBoundary
{
    private const string GeometryResourceName =
        "AlongTheWay.Core.Superchargers.Boundaries.turkey-admin0.geojson";
    private const double CountryLabelToleranceKm = 1;
    private static readonly IReadOnlyList<Polygon> Polygons = LoadPolygons();

    public static bool Contains(double latitude, double longitude, string? countryHint = null)
    {
        if (Polygons.Any(polygon =>
                Contains(polygon.OuterRing, latitude, longitude) &&
                !polygon.Holes.Any(hole => Contains(hole, latitude, longitude))))
        {
            return true;
        }

        return HasTurkishCountrySuffix(countryHint) &&
            GetDistanceToBoundaryKm(latitude, longitude) <= CountryLabelToleranceKm;
    }

    private static bool Contains(
        IReadOnlyList<(double Longitude, double Latitude)> ring,
        double latitude,
        double longitude)
    {
        var inside = false;
        for (var i = 0; i < ring.Count; i++)
        {
            var current = ring[i];
            var previous = ring[(i + ring.Count - 1) % ring.Count];
            if ((current.Latitude > latitude) != (previous.Latitude > latitude) &&
                longitude < (previous.Longitude - current.Longitude) *
                (latitude - current.Latitude) /
                (previous.Latitude - current.Latitude) + current.Longitude)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static double GetDistanceToBoundaryKm(double latitude, double longitude)
    {
        var longitudeScale = 111.32 * Math.Cos(latitude * Math.PI / 180);
        const double latitudeScale = 110.57;
        var shortestDistance = double.PositiveInfinity;

        foreach (var polygon in Polygons)
        {
            MeasureRing(polygon.OuterRing);
            foreach (var hole in polygon.Holes)
            {
                MeasureRing(hole);
            }
        }

        return shortestDistance;

        void MeasureRing(IReadOnlyList<(double Longitude, double Latitude)> ring)
        {
            for (var i = 0; i < ring.Count; i++)
            {
                var start = ring[i];
                var end = ring[(i + 1) % ring.Count];
                var startX = (start.Longitude - longitude) * longitudeScale;
                var startY = (start.Latitude - latitude) * latitudeScale;
                var endX = (end.Longitude - longitude) * longitudeScale;
                var endY = (end.Latitude - latitude) * latitudeScale;
                var deltaX = endX - startX;
                var deltaY = endY - startY;
                var lengthSquared = deltaX * deltaX + deltaY * deltaY;
                var projection = lengthSquared == 0
                    ? 0
                    : Math.Clamp(-(startX * deltaX + startY * deltaY) / lengthSquared, 0, 1);
                var distanceX = startX + projection * deltaX;
                var distanceY = startY + projection * deltaY;
                shortestDistance = Math.Min(
                    shortestDistance,
                    Math.Sqrt(distanceX * distanceX + distanceY * distanceY));
            }
        }
    }

    private static bool HasTurkishCountrySuffix(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.EndsWith(", TR", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(", Turkey", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(", Turkiye", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(", Türkiye", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<Polygon> LoadPolygons()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(GeometryResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded Turkey boundary resource '{GeometryResourceName}' was not found.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (!TryGetProperty(root, "coordinates", out var coordinates) ||
            coordinates.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Embedded Turkey boundary GeoJSON is malformed.");
        }

        var polygons = new List<Polygon>();
        foreach (var polygon in coordinates.EnumerateArray())
        {
            if (polygon.ValueKind != JsonValueKind.Array || polygon.GetArrayLength() == 0)
            {
                throw new InvalidDataException("Embedded Turkey boundary contains an invalid polygon.");
            }

            var rings = polygon.EnumerateArray()
                .Select(ParseRing)
                .ToArray();
            polygons.Add(new Polygon(rings[0], rings.Skip(1).ToArray()));
        }

        return polygons;
    }

    private static IReadOnlyList<(double Longitude, double Latitude)> ParseRing(JsonElement ring)
    {
        if (ring.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Embedded Turkey boundary contains an invalid ring.");
        }

        var points = new List<(double Longitude, double Latitude)>();
        foreach (var position in ring.EnumerateArray())
        {
            if (position.ValueKind != JsonValueKind.Array ||
                position.GetArrayLength() < 2 ||
                position[0].ValueKind != JsonValueKind.Number ||
                position[1].ValueKind != JsonValueKind.Number)
            {
                throw new InvalidDataException("Embedded Turkey boundary contains an invalid position.");
            }

            points.Add((position[0].GetDouble(), position[1].GetDouble()));
        }

        if (points.Count < 4)
        {
            throw new InvalidDataException("Embedded Turkey boundary ring has too few positions.");
        }

        return points;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private sealed record Polygon(
        IReadOnlyList<(double Longitude, double Latitude)> OuterRing,
        IReadOnlyList<IReadOnlyList<(double Longitude, double Latitude)>> Holes);
}
