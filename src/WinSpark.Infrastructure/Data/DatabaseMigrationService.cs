using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.Infrastructure.Data;

public sealed class DatabaseMigrationService
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ISchemaVersionRepository _schemaVersion;
    private readonly ILogger<DatabaseMigrationService> _logger;

    public DatabaseMigrationService(
        SqliteConnectionFactory connectionFactory,
        ISchemaVersionRepository schemaVersion,
        ILogger<DatabaseMigrationService> logger)
    {
        _connectionFactory = connectionFactory;
        _schemaVersion = schemaVersion;
        _logger = logger;
    }

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await _connectionFactory.InitializeDatabasePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS SchemaVersions (
                Version INTEGER PRIMARY KEY,
                Description TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        var current = await _schemaVersion.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);

        if (current < 1)
            await ApplyMigration1Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 2)
            await ApplyMigration2Async(connection, cancellationToken).ConfigureAwait(false);

        var final = await _schemaVersion.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);
        if (final < WinSparkConstants.SchemaVersion)
        {
            await _schemaVersion.SetVersionAsync(WinSparkConstants.SchemaVersion, "Stabilization sprint schema", cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Database schema at version {Version}", WinSparkConstants.SchemaVersion);
    }

    private async Task ApplyMigration1Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 1: baseline schema marker");
        await _schemaVersion.SetVersionAsync(1, "Phase-1/2 baseline tables", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration2Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 2: retention indexes and dead letter table");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS EventBusDeadLetters (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventType TEXT NOT NULL,
                HandlerName TEXT NOT NULL,
                ErrorMessage TEXT NOT NULL,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_EventBusDeadLetters_OccurredAtUtc ON EventBusDeadLetters(OccurredAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_Logs_TimestampUtc_Retention ON Logs(TimestampUtc);
            CREATE INDEX IF NOT EXISTS IX_Events_OccurredAtUtc_Retention ON Events(OccurredAtUtc);
            CREATE INDEX IF NOT EXISTS IX_Notifications_ReceivedAtUtc_Retention ON Notifications(ReceivedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_AutomationAuditTrail_ExecutedAtUtc_Retention ON AutomationAuditTrail(ExecutedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ApplicationSnapshots_CapturedAtUtc_Retention ON ApplicationSnapshots(CapturedAtUtc);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(2, "Retention indexes and dead letter store", cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
