using System.Globalization;
using System.Text.Json;

namespace AlongTheWay.Core.Superchargers;

public static class TeslaLocationsParser
{
    private static readonly string[] CategoryFields =
        ["type", "category", "categoryName", "chargerType", "locationType", "network", "serviceType"];
    private static readonly string[] IdFields = ["id", "locationId", "siteId", "chargerId"];
    private static readonly string[] NameFields = ["name", "siteName", "title"];
    private static readonly string[] StatusFields = ["isActive", "active", "status", "operationalStatus"];
    private static readonly HashSet<string> ActiveStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "active", "available", "in service", "in_service", "online", "open", "operational"
    };
    private static readonly HashSet<string> InactiveStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "closed", "decommissioned", "inactive", "offline", "temporarily closed",
        "temporarily_closed", "under construction", "under_construction"
    };

    public static IReadOnlyList<Supercharger> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var stations = new List<Supercharger>();
        var providerIds = new HashSet<string>(StringComparer.Ordinal);
        var candidateCount = 0;

        Visit(document.RootElement, stations, providerIds, ref candidateCount);

        if (candidateCount == 0)
        {
            throw new InvalidDataException(
                "Tesla's response did not contain recognizable Supercharger location records.");
        }

        return stations;
    }

    private static void Visit(
        JsonElement element,
        List<Supercharger> stations,
        HashSet<string> providerIds,
        ref int candidateCount)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (IsSupercharger(element))
            {
                candidateCount++;
                var station = ParseStation(element);
                if (station is not null)
                {
                    if (!providerIds.Add(station.ProviderId))
                    {
                        throw new InvalidDataException(
                            $"Tesla's response contains duplicate Supercharger id '{station.ProviderId}'.");
                    }

                    stations.Add(station);
                }
            }

            foreach (var property in element.EnumerateObject())
            {
                Visit(property.Value, stations, providerIds, ref candidateCount);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                Visit(item, stations, providerIds, ref candidateCount);
            }
        }
    }

    private static bool IsSupercharger(JsonElement element)
    {
        foreach (var field in CategoryFields)
        {
            if (TryGetProperty(element, field, out var value) &&
                ContainsSupercharger(value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsSupercharger(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString()?.Contains("supercharger", StringComparison.OrdinalIgnoreCase) == true;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if ((property.Name.Equals("name", StringComparison.OrdinalIgnoreCase) ||
                     property.Name.Equals("type", StringComparison.OrdinalIgnoreCase)) &&
                    property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString()?.Contains("supercharger", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Supercharger? ParseStation(JsonElement element)
    {
        if (!ReadActiveState(element))
        {
            return null;
        }

        var id = ReadString(element, IdFields);
        var name = ReadString(element, NameFields);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidDataException("A Tesla Supercharger record is missing its stable id or name.");
        }

        var coordinates = ReadCoordinates(element);
        if (coordinates is null)
        {
            throw new InvalidDataException(
                $"Active Tesla Supercharger '{id}' is missing valid latitude/longitude coordinates.");
        }

        var (latitude, longitude) = coordinates.Value;
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            throw new InvalidDataException($"Tesla Supercharger '{id}' has out-of-range coordinates.");
        }

        return new Supercharger(id, name, ReadAddress(element), latitude, longitude);
    }

    private static bool ReadActiveState(JsonElement element)
    {
        foreach (var field in StatusFields)
        {
            if (!TryGetProperty(element, field, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                var status = value.GetString()?.Replace('_', ' ').Trim();
                if (status is not null)
                {
                    if (ActiveStatuses.Contains(status) || ActiveStatuses.Contains(status.Replace(' ', '_')))
                    {
                        return true;
                    }

                    if (InactiveStatuses.Contains(status) || InactiveStatuses.Contains(status.Replace(' ', '_')))
                    {
                        return false;
                    }
                }
            }

            throw new InvalidDataException(
                $"Tesla Supercharger record contains an unsupported '{field}' active/status value.");
        }

        throw new InvalidDataException(
            "Tesla Supercharger record did not include a recognized active/status field.");
    }

    private static (decimal Latitude, decimal Longitude)? ReadCoordinates(JsonElement element)
    {
        if (TryReadNumber(element, ["latitude", "lat"], out var latitude) &&
            TryReadNumber(element, ["longitude", "long", "lon", "lng"], out var longitude))
        {
            return (latitude, longitude);
        }

        foreach (var propertyName in new[] { "location", "coordinates", "geo", "geometry" })
        {
            if (!TryGetProperty(element, propertyName, out var nested))
            {
                continue;
            }

            if (nested.ValueKind == JsonValueKind.Array && nested.GetArrayLength() >= 2 &&
                TryReadDecimal(nested[1], out latitude) &&
                TryReadDecimal(nested[0], out longitude))
            {
                return (latitude, longitude);
            }

            if (nested.ValueKind == JsonValueKind.Object)
            {
                var result = ReadCoordinates(nested);
                if (result is not null)
                {
                    return result;
                }
            }
        }

        return null;
    }

    private static string? ReadAddress(JsonElement element)
    {
        foreach (var field in new[] { "formattedAddress", "address", "locationAddress" })
        {
            if (!TryGetProperty(element, field, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            if (value.ValueKind == JsonValueKind.Object)
            {
                var formatted = ReadString(value, ["formattedAddress", "label", "streetAddress"]);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    return formatted;
                }

                var parts = new[] { "street", "city", "state", "postalCode", "country" }
                    .Select(part => ReadString(value, [part]))
                    .Where(part => !string.IsNullOrWhiteSpace(part));
                var joined = string.Join(", ", parts);
                return joined.Length == 0 ? null : joined;
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, IReadOnlyList<string> fields)
    {
        foreach (var field in fields)
        {
            if (!TryGetProperty(element, field, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            if (value.ValueKind == JsonValueKind.Number)
            {
                return value.ToString();
            }
        }

        return null;
    }

    private static bool TryReadNumber(
        JsonElement element,
        IReadOnlyList<string> fields,
        out decimal result)
    {
        foreach (var field in fields)
        {
            if (TryGetProperty(element, field, out var value) && TryReadDecimal(value, out result))
            {
                return true;
            }
        }

        result = default;
        return false;
    }

    private static bool TryReadDecimal(JsonElement value, out decimal result)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDecimal(out result);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return decimal.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result);
        }

        result = default;
        return false;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
