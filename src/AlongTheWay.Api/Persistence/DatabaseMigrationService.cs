using System.Reflection;
using Npgsql;

namespace AlongTheWay.Api.Persistence;

public sealed class DatabaseMigrationService(NpgsqlDataSource dataSource) : IHostedService
{
    private const string MigrationId = "001_initial_superchargers";
    private const string MigrationResourceName =
        "AlongTheWay.Api.Persistence.Migrations.001_initial_superchargers.sql";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(68421071)",
            connection,
            transaction))
        {
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var tableCommand = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                migration_id text PRIMARY KEY,
                applied_at_utc timestamp with time zone NOT NULL
            )
            """,
            connection,
            transaction))
        {
            await tableCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var checkCommand = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE migration_id = @migration_id)",
            connection,
            transaction);
        checkCommand.Parameters.AddWithValue("migration_id", MigrationId);
        if (await checkCommand.ExecuteScalarAsync(cancellationToken) is true)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var migrationSql = ReadMigrationSql();
        await using (var migrationCommand = new NpgsqlCommand(migrationSql, connection, transaction))
        {
            await migrationCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var recordCommand = new NpgsqlCommand(
            """
            INSERT INTO schema_migrations (migration_id, applied_at_utc)
            VALUES (@migration_id, @applied_at_utc)
            """,
            connection,
            transaction))
        {
            recordCommand.Parameters.AddWithValue("migration_id", MigrationId);
            recordCommand.Parameters.AddWithValue("applied_at_utc", DateTimeOffset.UtcNow);
            await recordCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static string ReadMigrationSql()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(MigrationResourceName)
            ?? throw new InvalidOperationException($"Embedded database migration '{MigrationResourceName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
