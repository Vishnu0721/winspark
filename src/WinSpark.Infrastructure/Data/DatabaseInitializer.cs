using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace WinSpark.Infrastructure.Data;

public sealed class DatabaseInitializer
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(SqliteConnectionFactory connectionFactory, ILogger<DatabaseInitializer> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _connectionFactory.InitializeDatabasePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS Applications (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessName TEXT NOT NULL,
                FriendlyName TEXT NOT NULL,
                ExecutablePath TEXT NOT NULL DEFAULT '',
                FirstSeenUtc TEXT NOT NULL,
                LastSeenUtc TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Applications_ProcessName ON Applications(ProcessName);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ApplicationSnapshots (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ApplicationId INTEGER NULL,
                WindowHandle INTEGER NOT NULL,
                WindowTitle TEXT NOT NULL,
                ProcessName TEXT NOT NULL,
                ProcessId INTEGER NOT NULL,
                MemoryBytes INTEGER NOT NULL DEFAULT 0,
                CpuPercent REAL NOT NULL DEFAULT 0,
                WindowState INTEGER NOT NULL DEFAULT 0,
                IsActive INTEGER NOT NULL DEFAULT 0,
                CapturedAtUtc TEXT NOT NULL,
                FOREIGN KEY (ApplicationId) REFERENCES Applications(Id)
            );
            CREATE INDEX IF NOT EXISTS IX_ApplicationSnapshots_CapturedAtUtc ON ApplicationSnapshots(CapturedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_ApplicationSnapshots_WindowHandle ON ApplicationSnapshots(WindowHandle);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS Events (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventType INTEGER NOT NULL,
                ProcessName TEXT NOT NULL,
                ProcessId INTEGER NOT NULL,
                WindowHandle INTEGER NOT NULL DEFAULT 0,
                WindowTitle TEXT NOT NULL DEFAULT '',
                Details TEXT NOT NULL DEFAULT '',
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Events_OccurredAtUtc ON Events(OccurredAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS Logs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Level TEXT NOT NULL,
                Message TEXT NOT NULL,
                Source TEXT NOT NULL DEFAULT '',
                Exception TEXT NULL,
                TimestampUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Logs_TimestampUtc ON Logs(TimestampUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS Settings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AutomationRules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                TriggerTypeId TEXT NOT NULL,
                TriggerConfigJson TEXT NOT NULL DEFAULT '{}',
                ConditionsJson TEXT NOT NULL DEFAULT '[]',
                ActionsJson TEXT NOT NULL DEFAULT '[]',
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationRules_IsEnabled ON AutomationRules(IsEnabled);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AutomationAuditTrail (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RuleId INTEGER NULL,
                RuleName TEXT NOT NULL DEFAULT '',
                TriggeredBy TEXT NOT NULL DEFAULT '',
                ActionName TEXT NOT NULL,
                TargetWindowHandle INTEGER NOT NULL DEFAULT 0,
                TargetProcessName TEXT NOT NULL DEFAULT '',
                TargetWindowTitle TEXT NOT NULL DEFAULT '',
                ExecutedAtUtc TEXT NOT NULL,
                Result INTEGER NOT NULL DEFAULT 0,
                Success INTEGER NOT NULL DEFAULT 0,
                Details TEXT NOT NULL DEFAULT '',
                ErrorMessage TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationAuditTrail_ExecutedAtUtc ON AutomationAuditTrail(ExecutedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS Notifications (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ApplicationName TEXT NOT NULL,
                Title TEXT NOT NULL DEFAULT '',
                Message TEXT NOT NULL DEFAULT '',
                AppUserModelId TEXT NOT NULL DEFAULT '',
                NotificationId TEXT NOT NULL,
                ReceivedAtUtc TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Notifications_NotificationId ON Notifications(NotificationId);
            CREATE INDEX IF NOT EXISTS IX_Notifications_ReceivedAtUtc ON Notifications(ReceivedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ApplicationProfiles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessName TEXT NOT NULL,
                FriendlyName TEXT NOT NULL,
                ExecutablePath TEXT NOT NULL DEFAULT '',
                ProcessInformationJson TEXT NOT NULL DEFAULT '{}',
                DetectedControlsJson TEXT NOT NULL DEFAULT '[]',
                DetectedPatternsJson TEXT NOT NULL DEFAULT '[]',
                SupportedActionsJson TEXT NOT NULL DEFAULT '[]',
                AutomationCapabilitiesJson TEXT NOT NULL DEFAULT '[]',
                ProfiledAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_ApplicationProfiles_ProcessName ON ApplicationProfiles(ProcessName);
            """, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("SQLite database initialized at {Path}", SqliteConnectionFactory.GetDefaultDatabasePath());
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
