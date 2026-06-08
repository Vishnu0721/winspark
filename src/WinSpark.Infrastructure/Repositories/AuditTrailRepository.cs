using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AuditTrailRepository : IAuditTrailRepository, IRetentionCapableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AuditTrailRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AuditTrailEntity entry, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AutomationAuditTrail
            (RuleId, RuleName, TriggeredBy, ActionName, TargetWindowHandle, TargetProcessName, TargetWindowTitle, ExecutedAtUtc, Result, Success, Details, ErrorMessage)
            VALUES ($ruleId, $ruleName, $triggeredBy, $actionName, $handle, $process, $title, $executed, $result, $success, $details, $error);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$ruleId", entry.RuleId.HasValue ? entry.RuleId.Value : DBNull.Value);
        command.Parameters.AddWithValue("$ruleName", entry.RuleName);
        command.Parameters.AddWithValue("$triggeredBy", entry.TriggeredBy);
        command.Parameters.AddWithValue("$actionName", entry.ActionName);
        command.Parameters.AddWithValue("$handle", entry.TargetWindowHandle);
        command.Parameters.AddWithValue("$process", entry.TargetProcessName);
        command.Parameters.AddWithValue("$title", entry.TargetWindowTitle);
        command.Parameters.AddWithValue("$executed", entry.ExecutedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$result", (int)entry.Result);
        command.Parameters.AddWithValue("$success", entry.Success ? 1 : 0);
        command.Parameters.AddWithValue("$details", entry.Details);
        command.Parameters.AddWithValue("$error", (object?)entry.ErrorMessage ?? DBNull.Value);

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<AuditTrailEntity>> GetRecentAsync(int count = 200, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, RuleId, RuleName, TriggeredBy, ActionName, TargetWindowHandle, TargetProcessName, TargetWindowTitle,
                   ExecutedAtUtc, Result, Success, Details, ErrorMessage
            FROM AutomationAuditTrail ORDER BY ExecutedAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$count", count);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AuditTrailEntity>> GetByRuleIdAsync(long ruleId, int count = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, RuleId, RuleName, TriggeredBy, ActionName, TargetWindowHandle, TargetProcessName, TargetWindowTitle,
                   ExecutedAtUtc, Result, Success, Details, ErrorMessage
            FROM AutomationAuditTrail WHERE RuleId = $ruleId ORDER BY ExecutedAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$ruleId", ruleId);
        command.Parameters.AddWithValue("$count", count);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<AuditTrailEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<AuditTrailEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AuditTrailEntity
            {
                Id = reader.GetInt64(0),
                RuleId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                RuleName = reader.GetString(2),
                TriggeredBy = reader.GetString(3),
                ActionName = reader.GetString(4),
                TargetWindowHandle = reader.GetInt64(5),
                TargetProcessName = reader.GetString(6),
                TargetWindowTitle = reader.GetString(7),
                ExecutedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Result = (AuditResultKind)reader.GetInt32(9),
                Success = reader.GetInt32(10) == 1,
                Details = reader.GetString(11),
                ErrorMessage = reader.IsDBNull(12) ? null : reader.GetString(12)
            });
        }
        return list;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await RetentionRepositoryExtensions.DeleteOlderThanAsync(connection, "AutomationAuditTrail", "ExecutedAtUtc", cutoffUtc, cancellationToken).ConfigureAwait(false);
    }
}
