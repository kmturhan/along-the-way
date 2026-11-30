using AlongTheWay.Core.Superchargers;
using Npgsql;

namespace AlongTheWay.Api.Persistence;

public sealed class PostgresSuperchargerRepository(NpgsqlDataSource dataSource) : ISuperchargerRepository
{
    public async Task<SuperchargerSnapshot> SaveSnapshotAsync(
        IReadOnlyList<Supercharger> stations,
        DateTimeOffset fetchedAtUtc,
        CancellationToken cancellationToken)
    {
        var snapshotId = Guid.NewGuid();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var snapshotCommand = new NpgsqlCommand(
            """
            INSERT INTO tesla_supercharger_snapshots (id, fetched_at_utc, station_count)
            VALUES (@id, @fetched_at_utc, @station_count)
            """,
            connection,
            transaction))
        {
            snapshotCommand.Parameters.AddWithValue("id", snapshotId);
            snapshotCommand.Parameters.AddWithValue("fetched_at_utc", fetchedAtUtc);
            snapshotCommand.Parameters.AddWithValue("station_count", stations.Count);
            await snapshotCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var station in stations)
        {
            await using var stationCommand = new NpgsqlCommand(
                """
                INSERT INTO tesla_superchargers
                    (provider_id, name, address, latitude, longitude, latest_snapshot_id)
                VALUES
                    (@provider_id, @name, @address, @latitude, @longitude, @snapshot_id)
                ON CONFLICT (provider_id) DO UPDATE SET
                    name = EXCLUDED.name,
                    address = EXCLUDED.address,
                    latitude = EXCLUDED.latitude,
                    longitude = EXCLUDED.longitude,
                    latest_snapshot_id = EXCLUDED.latest_snapshot_id
                """,
                connection,
                transaction);
            stationCommand.Parameters.AddWithValue("provider_id", station.ProviderId);
            stationCommand.Parameters.AddWithValue("name", station.Name);
            stationCommand.Parameters.AddWithValue("address", (object?)station.Address ?? DBNull.Value);
            stationCommand.Parameters.AddWithValue("latitude", station.Latitude);
            stationCommand.Parameters.AddWithValue("longitude", station.Longitude);
            stationCommand.Parameters.AddWithValue("snapshot_id", snapshotId);
            await stationCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return new SuperchargerSnapshot(snapshotId, fetchedAtUtc, stations.Count, stations);
    }

    public async Task<SuperchargerSnapshot?> GetLatestSnapshotAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        Guid snapshotId;
        DateTimeOffset fetchedAtUtc;
        int stationCount;
        await using (var snapshotCommand = new NpgsqlCommand(
            """
            SELECT id, fetched_at_utc, station_count
            FROM tesla_supercharger_snapshots
            ORDER BY fetched_at_utc DESC, id DESC
            LIMIT 1
            """,
            connection))
        {
            await using var reader = await snapshotCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            snapshotId = reader.GetGuid(0);
            fetchedAtUtc = reader.GetFieldValue<DateTimeOffset>(1);
            stationCount = reader.GetInt32(2);
        }

        var stations = new List<Supercharger>(stationCount);
        await using (var stationsCommand = new NpgsqlCommand(
            """
            SELECT provider_id, name, address, latitude, longitude
            FROM tesla_superchargers
            WHERE latest_snapshot_id = @snapshot_id
            ORDER BY name, provider_id
            """,
            connection))
        {
            stationsCommand.Parameters.AddWithValue("snapshot_id", snapshotId);
            await using var reader = await stationsCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                stations.Add(new Supercharger(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetDecimal(3),
                    reader.GetDecimal(4)));
            }
        }

        return new SuperchargerSnapshot(snapshotId, fetchedAtUtc, stationCount, stations);
    }
}
