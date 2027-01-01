using System.Reflection;
using Npgsql;

namespace AlongTheWay.Api.Persistence;

public sealed class DatabaseMigrationService(NpgsqlDataSource dataSource) : IHostedService
{
    private const string MigrationResourcePrefix = "AlongTheWay.Api.Persistence.Migrations.";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using (var tableCommand = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                migration_id text PRIMARY KEY,
                applied_at_utc timestamp with time zone NOT NULL
            )
            """,
            connection))
        {
            await tableCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var resources = Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(name => name.StartsWith(MigrationResourcePrefix, StringComparison.Ordinal) &&
                name.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal);

        foreach (var resourceName in resources)
        {
            var migrationId = resourceName[MigrationResourcePrefix.Length..^".sql".Length];
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var lockCommand = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(68421071)",
                connection,
                transaction))
            {
                await lockCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var checkCommand = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE migration_id = @migration_id)",
                connection,
                transaction);
            checkCommand.Parameters.AddWithValue("migration_id", migrationId);
            if (await checkCommand.ExecuteScalarAsync(cancellationToken) is true)
            {
                await transaction.CommitAsync(cancellationToken);
                continue;
            }

            await using (var migrationCommand = new NpgsqlCommand(
                ReadMigrationSql(resourceName),
                connection,
                transaction))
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
                recordCommand.Parameters.AddWithValue("migration_id", migrationId);
                recordCommand.Parameters.AddWithValue("applied_at_utc", DateTimeOffset.UtcNow);
                await recordCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static string ReadMigrationSql(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded database migration '{resourceName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
