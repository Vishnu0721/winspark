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

        if (current < 3)
            await ApplyMigration3Async(connection, cancellationToken).ConfigureAwait(false);

        var final = await _schemaVersion.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);
        if (final < WinSparkConstants.SchemaVersion)
        {
            await _schemaVersion.SetVersionAsync(WinSparkConstants.SchemaVersion, "Phase-3 AI intelligence schema", cancellationToken).ConfigureAwait(false);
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

    private async Task ApplyMigration3Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 3: Phase-3 AI tables");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AIProviders (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProviderId TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                ProviderKind TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 0,
                IsPrimary INTEGER NOT NULL DEFAULT 0,
                ApiKeyEncrypted TEXT NOT NULL DEFAULT '',
                BaseUrl TEXT NOT NULL DEFAULT '',
                DefaultModel TEXT NOT NULL DEFAULT '',
                Priority INTEGER NOT NULL DEFAULT 99,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS AIUsage (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProviderId TEXT NOT NULL,
                Model TEXT NOT NULL,
                Operation TEXT NOT NULL,
                PromptTokens INTEGER NOT NULL DEFAULT 0,
                CompletionTokens INTEGER NOT NULL DEFAULT 0,
                EstimatedCostUsd REAL NOT NULL DEFAULT 0,
                Success INTEGER NOT NULL DEFAULT 1,
                ErrorMessage TEXT,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AIUsage_OccurredAtUtc ON AIUsage(OccurredAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AIConversations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionId TEXT NOT NULL,
                Role TEXT NOT NULL,
                Content TEXT NOT NULL,
                ProviderId TEXT NOT NULL DEFAULT '',
                Model TEXT NOT NULL DEFAULT '',
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AIConversations_SessionId ON AIConversations(SessionId, CreatedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AIMemory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                MemoryKind TEXT NOT NULL,
                Key TEXT NOT NULL,
                ContentJson TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                UNIQUE(MemoryKind, Key)
            );
            CREATE TABLE IF NOT EXISTS Recommendations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RecommendationId TEXT NOT NULL UNIQUE,
                Category TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                Confidence REAL NOT NULL DEFAULT 0,
                SuggestedRuleJson TEXT,
                IsDismissed INTEGER NOT NULL DEFAULT 0,
                IsAccepted INTEGER NOT NULL DEFAULT 0,
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ContextSnapshots (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SnapshotId TEXT NOT NULL UNIQUE,
                ContextJson TEXT NOT NULL,
                Summary TEXT NOT NULL DEFAULT '',
                ActiveProcessName TEXT NOT NULL DEFAULT '',
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ContextSnapshots_CapturedAtUtc ON ContextSnapshots(CapturedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS IntentHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OriginalInput TEXT NOT NULL,
                InterpretedIntent TEXT NOT NULL,
                DraftRuleJson TEXT,
                WasApproved INTEGER NOT NULL DEFAULT 0,
                WasRejected INTEGER NOT NULL DEFAULT 0,
                ProcessedAtUtc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(3, "Phase-3 AI intelligence tables", cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
