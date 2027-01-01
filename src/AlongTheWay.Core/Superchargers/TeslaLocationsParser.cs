using System.Globalization;
using System.Text.Json;

namespace AlongTheWay.Core.Superchargers;

public static class TeslaLocationsParser
{
    public static IReadOnlyList<Supercharger> Parse(string json)
    {
        return ParseStations(json)
            .Select(station => new Supercharger(
                station.ExternalId,
                station.DisplayName,
                null,
                station.Latitude,
                station.Longitude))
            .ToArray();
    }

    public static IReadOnlyList<StationRecord> ParseStations(string json)
    {
        using var document = JsonDocument.Parse(json);
        var records = GetLocationRecords(document.RootElement);
        var stations = new List<StationRecord>();
        var providerIds = new HashSet<string>(StringComparer.Ordinal);
        var superchargerCount = 0;

        foreach (var record in records.EnumerateArray())
        {
            if (record.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Tesla locations data contains a non-object record.");
            }

            if (!TryGetProperty(record, "supercharger_function", out var function))
            {
                continue;
            }

            if (function.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Tesla supercharger_function must be a JSON object.");
            }

            superchargerCount++;
            if (!IsActive(function))
            {
                continue;
            }

            var providerId = GetRequiredString(record, "uuid");
            var coordinates = GetCoordinates(record, function, providerId);
            var name = GetName(function, record, providerId);
            if (!TurkeyBoundary.Contains(
                    (double)coordinates.Latitude,
                    (double)coordinates.Longitude,
                    name))
            {
                continue;
            }

            if (!providerIds.Add(providerId))
            {
                throw new InvalidDataException(
                    $"Tesla's response contains duplicate Supercharger id '{providerId}'.");
            }

            var externalIds = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["tesla_uuid"] = providerId
            };
            var locationSlug = TryGetString(record, "location_url_slug");
            if (!string.IsNullOrWhiteSpace(locationSlug))
            {
                externalIds["tesla_location_slug"] = locationSlug;
            }

            stations.Add(new StationRecord(
                "tesla",
                providerId,
                "Tesla",
                null,
                null,
                coordinates.Latitude,
                coordinates.Longitude,
                "Tesla Supercharger",
                name,
                externalIds,
                record.GetRawText()));
        }

        if (superchargerCount == 0)
        {
            throw new InvalidDataException(
                "Tesla's response did not contain recognizable supercharger_function records.");
        }

        return stations;
    }

    private static JsonElement GetLocationRecords(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !TryGetProperty(root, "data", out var responseData) ||
            responseData.ValueKind != JsonValueKind.Object ||
            !TryGetProperty(responseData, "success", out var success) ||
            success.ValueKind != JsonValueKind.True ||
            !TryGetProperty(responseData, "data", out var records) ||
            records.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException(
                "Tesla response did not match the expected { data: { success: true, data: [...] } } structure.");
        }

        return records;
    }

    private static bool IsActive(JsonElement function)
    {
        var projectStatus = GetRequiredString(function, "project_status");
        var siteStatus = GetRequiredString(function, "site_status");

        if (projectStatus.Equals("Open", StringComparison.OrdinalIgnoreCase) &&
            siteStatus.Equals("open", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IsKnownInactiveStatus(projectStatus) || IsKnownInactiveStatus(siteStatus))
        {
            return false;
        }

        throw new InvalidDataException(
            $"Tesla returned unrecognized Supercharger status values: project_status='{projectStatus}', site_status='{siteStatus}'.");
    }

    private static bool IsKnownInactiveStatus(string status) =>
        status.Equals("Closed", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Coming Soon", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Planned", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Under Construction", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Inactive", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Decommissioned", StringComparison.OrdinalIgnoreCase);

    private static (decimal Latitude, decimal Longitude) GetCoordinates(
        JsonElement record,
        JsonElement function,
        string providerId)
    {
        var latitude = TryGetDecimal(function, "actual_latitude") ??
            TryGetDecimal(record, "latitude");
        var longitude = TryGetDecimal(function, "actual_longitude") ??
            TryGetDecimal(record, "longitude");
        if (latitude is null || longitude is null)
        {
            throw new InvalidDataException(
                $"Active Tesla Supercharger '{providerId}' is missing valid coordinates.");
        }

        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            throw new InvalidDataException(
                $"Tesla Supercharger '{providerId}' has out-of-range coordinates.");
        }

        return (latitude.Value, longitude.Value);
    }

    private static string GetName(JsonElement function, JsonElement record, string providerId)
    {
        var functionName = TryGetString(function, "coming_soon_name");
        if (!string.IsNullOrWhiteSpace(functionName))
        {
            return functionName;
        }

        var title = TryGetString(record, "title");
        if (!string.IsNullOrWhiteSpace(title) &&
            !title.Equals("locations", StringComparison.OrdinalIgnoreCase))
        {
            return title;
        }

        return $"Tesla Supercharger {providerId}";
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        var value = TryGetString(element, propertyName);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException(
                $"Tesla Supercharger record is missing the required '{propertyName}' field.");
        }

        return value;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.ToString();
        }

        return null;
    }

    private static decimal? TryGetDecimal(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String &&
            decimal.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out number))
        {
            return number;
        }

        return null;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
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
