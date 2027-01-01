using System.Text.Json;
using AlongTheWay.Core.Superchargers;
using Npgsql;
using NpgsqlTypes;

namespace AlongTheWay.Api.Persistence;

public sealed class PostgresStationRepository(NpgsqlDataSource dataSource) : IStationRepository
{
    public async Task<StationSnapshot> SaveSnapshotAsync(
        string sourceId,
        IReadOnlyList<StationRecord> stations,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken)
    {
        if (stations.Any(station => !station.SourceId.Equals(sourceId, StringComparison.Ordinal)))
        {
            throw new InvalidDataException("A provider returned a station with a different source id.");
        }

        var snapshotId = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO station_ingestion_snapshots
                (source_id, id, fetched_at_utc, station_count)
            VALUES
                (@source_id, @id, @fetched_at_utc, @station_count)
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("source_id", sourceId);
            command.Parameters.AddWithValue("id", snapshotId);
            command.Parameters.AddWithValue("fetched_at_utc", fetchedAtUtc);
            command.Parameters.AddWithValue("station_count", stations.Count);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var station in stations)
        {
            using var externalIds = JsonDocument.Parse(JsonSerializer.Serialize(station.ExternalIds));
            using var providerMetadata = JsonDocument.Parse(station.ProviderMetadataJson);
            if (providerMetadata.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Provider metadata must be a JSON object.");
            }

            await using var command = new NpgsqlCommand(
                """
                INSERT INTO charging_stations
                    (source_id, external_id, operator_name, city, district,
                     latitude, longitude, provider_name, display_name,
                     external_ids, provider_metadata, latest_snapshot_id)
                VALUES
                    (@source_id, @external_id, @operator_name, @city, @district,
                     @latitude, @longitude, @provider_name, @display_name,
                     @external_ids, @provider_metadata, @snapshot_id)
                ON CONFLICT (source_id, external_id) DO UPDATE SET
                    operator_name = EXCLUDED.operator_name,
                    city = EXCLUDED.city,
                    district = EXCLUDED.district,
                    latitude = EXCLUDED.latitude,
                    longitude = EXCLUDED.longitude,
                    provider_name = EXCLUDED.provider_name,
                    display_name = EXCLUDED.display_name,
                    external_ids = EXCLUDED.external_ids,
                    provider_metadata = EXCLUDED.provider_metadata,
                    latest_snapshot_id = EXCLUDED.latest_snapshot_id
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("source_id", sourceId);
            command.Parameters.AddWithValue("external_id", station.ExternalId);
            command.Parameters.AddWithValue("operator_name", station.OperatorName);
            command.Parameters.AddWithValue("city", (object?)station.City ?? DBNull.Value);
            command.Parameters.AddWithValue("district", (object?)station.District ?? DBNull.Value);
            command.Parameters.AddWithValue("latitude", station.Latitude);
            command.Parameters.AddWithValue("longitude", station.Longitude);
            command.Parameters.AddWithValue("provider_name", (object?)station.ProviderName ?? DBNull.Value);
            command.Parameters.AddWithValue("display_name", station.DisplayName);
            command.Parameters.AddWithValue("external_ids", NpgsqlDbType.Jsonb, externalIds.RootElement.GetRawText());
            command.Parameters.AddWithValue("provider_metadata", NpgsqlDbType.Jsonb, providerMetadata.RootElement.GetRawText());
            command.Parameters.AddWithValue("snapshot_id", snapshotId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO station_source_status
                (source_id, state, last_attempt_utc, last_success_utc, last_station_count,
                 last_error_type, last_http_status_code)
            VALUES
                (@source_id, 'succeeded', @fetched_at_utc, @fetched_at_utc, @station_count,
                 NULL, NULL)
            ON CONFLICT (source_id) DO UPDATE SET
                state = 'succeeded',
                last_attempt_utc = EXCLUDED.last_attempt_utc,
                last_success_utc = EXCLUDED.last_success_utc,
                last_station_count = EXCLUDED.last_station_count,
                last_error_type = NULL,
                last_http_status_code = NULL
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("source_id", sourceId);
            command.Parameters.AddWithValue("fetched_at_utc", fetchedAtUtc);
            command.Parameters.AddWithValue("station_count", stations.Count);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new StationSnapshot(sourceId, snapshotId, fetchedAtUtc, stations.Count, stations);
    }

    public async Task<StationSnapshot?> GetLatestSnapshotAsync(
        string sourceId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        Guid snapshotId;
        DateTimeOffset fetchedAtUtc;
        int stationCount;
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, fetched_at_utc, station_count
            FROM station_ingestion_snapshots
            WHERE source_id = @source_id
            ORDER BY fetched_at_utc DESC, id DESC
            LIMIT 1
            """,
            connection))
        {
            command.Parameters.AddWithValue("source_id", sourceId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            snapshotId = reader.GetGuid(0);
            fetchedAtUtc = reader.GetFieldValue<DateTimeOffset>(1);
            stationCount = reader.GetInt32(2);
        }

        var stations = new List<StationRecord>(stationCount);
        await using (var command = new NpgsqlCommand(
            """
            SELECT external_id, operator_name, city, district, latitude, longitude,
                   provider_name, display_name, external_ids::text, provider_metadata::text
            FROM charging_stations
            WHERE source_id = @source_id AND latest_snapshot_id = @snapshot_id
            ORDER BY display_name, external_id
            """,
            connection))
        {
            command.Parameters.AddWithValue("source_id", sourceId);
            command.Parameters.AddWithValue("snapshot_id", snapshotId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var ids = JsonSerializer.Deserialize<Dictionary<string, string?>>(reader.GetString(8))
                    ?? new Dictionary<string, string?>();
                stations.Add(new StationRecord(
                    sourceId,
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetDecimal(4),
                    reader.GetDecimal(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.GetString(7),
                    ids,
                    reader.GetString(9)));
            }
        }

        return new StationSnapshot(sourceId, snapshotId, fetchedAtUtc, stationCount, stations);
    }

    public async Task RecordSourceAttemptAsync(
        string sourceId,
        DateTimeOffset attemptedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO station_source_status (source_id, state, last_attempt_utc)
            VALUES (@source_id, 'running', @attempted_at_utc)
            ON CONFLICT (source_id) DO UPDATE SET
                state = 'running',
                last_attempt_utc = EXCLUDED.last_attempt_utc
            """,
            connection);
        command.Parameters.AddWithValue("source_id", sourceId);
        command.Parameters.AddWithValue("attempted_at_utc", attemptedAtUtc);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecordSourceFailureAsync(
        string sourceId,
        DateTimeOffset attemptedAtUtc,
        string errorType,
        int? httpStatusCode,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO station_source_status
                (source_id, state, last_attempt_utc, last_error_type, last_http_status_code)
            VALUES
                (@source_id, 'failed', @attempted_at_utc, @error_type, @http_status_code)
            ON CONFLICT (source_id) DO UPDATE SET
                state = 'failed',
                last_attempt_utc = EXCLUDED.last_attempt_utc,
                last_error_type = EXCLUDED.last_error_type,
                last_http_status_code = EXCLUDED.last_http_status_code
            """,
            connection);
        command.Parameters.AddWithValue("source_id", sourceId);
        command.Parameters.AddWithValue("attempted_at_utc", attemptedAtUtc);
        command.Parameters.AddWithValue("error_type", errorType);
        command.Parameters.AddWithValue("http_status_code", (object?)httpStatusCode ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<StationSourceStatus?> GetSourceStatusAsync(
        string sourceId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT state, last_attempt_utc, last_success_utc, last_station_count,
                   last_error_type, last_http_status_code
            FROM station_source_status
            WHERE source_id = @source_id
            """,
            connection);
        command.Parameters.AddWithValue("source_id", sourceId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new StationSourceStatus(
            sourceId,
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5));
    }
}
