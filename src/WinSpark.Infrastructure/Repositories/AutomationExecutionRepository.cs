using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AutomationExecutionRepository : IAutomationExecutionRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public AutomationExecutionRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AutomationExecutionEntity execution, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AutomationExecutions (ExecutionId, RuleId, RuleName, Source, Status, StartedAtUtc, CompletedAtUtc, Error, VerificationResult, VerificationStatus, VerificationLevel, VerificationConfidence, ActionResultsJson)
            VALUES ($eid, $rid, $rname, $src, $status, $started, $completed, $error, $vresult, $vstatus, $vlevel, $vconf, $actions)
            RETURNING Id;
            """;
        Bind(command, execution);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task UpdateAsync(AutomationExecutionEntity execution, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AutomationExecutions SET
                Status=$status, CompletedAtUtc=$completed, Error=$error,
                VerificationResult=$vresult, VerificationStatus=$vstatus,
                VerificationLevel=$vlevel, VerificationConfidence=$vconf, ActionResultsJson=$actions
            WHERE ExecutionId=$eid;
            """;
        Bind(command, execution);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AutomationExecutionEntity?> GetByExecutionIdAsync(string executionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ExecutionId, RuleId, RuleName, Source, Status, StartedAtUtc, CompletedAtUtc, Error, VerificationResult, VerificationStatus, VerificationLevel, VerificationConfidence, ActionResultsJson FROM AutomationExecutions WHERE ExecutionId=$eid LIMIT 1;";
        command.Parameters.AddWithValue("$eid", executionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadEntity(reader) : null;
    }

    public async Task<IReadOnlyList<AutomationExecutionEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ExecutionId, RuleId, RuleName, Source, Status, StartedAtUtc, CompletedAtUtc, Error, VerificationResult, VerificationStatus, VerificationLevel, VerificationConfidence, ActionResultsJson FROM AutomationExecutions ORDER BY StartedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AutomationExecutionEntity>> GetByRuleIdAsync(long ruleId, int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ExecutionId, RuleId, RuleName, Source, Status, StartedAtUtc, CompletedAtUtc, Error, VerificationResult, VerificationStatus, VerificationLevel, VerificationConfidence, ActionResultsJson FROM AutomationExecutions WHERE RuleId=$rid ORDER BY StartedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$rid", ruleId);
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static void Bind(SqliteCommand command, AutomationExecutionEntity execution)
    {
        command.Parameters.AddWithValue("$eid", execution.ExecutionId);
        command.Parameters.AddWithValue("$rid", execution.RuleId);
        command.Parameters.AddWithValue("$rname", execution.RuleName);
        command.Parameters.AddWithValue("$src", execution.Source);
        command.Parameters.AddWithValue("$status", execution.Status);
        command.Parameters.AddWithValue("$started", execution.StartedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$completed", execution.CompletedAtUtc.HasValue ? execution.CompletedAtUtc.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$error", (object?)execution.Error ?? DBNull.Value);
        command.Parameters.AddWithValue("$vresult", (object?)execution.VerificationResult ?? DBNull.Value);
        command.Parameters.AddWithValue("$vstatus", execution.VerificationStatus);
        command.Parameters.AddWithValue("$vlevel", execution.VerificationLevel);
        command.Parameters.AddWithValue("$vconf", execution.VerificationConfidence);
        command.Parameters.AddWithValue("$actions", execution.ActionResultsJson);
    }

    private static async Task<IReadOnlyList<AutomationExecutionEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<AutomationExecutionEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(ReadEntity(reader));
        return list;
    }

    private static AutomationExecutionEntity ReadEntity(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ExecutionId = reader.GetString(1),
        RuleId = reader.GetInt64(2),
        RuleName = reader.GetString(3),
        Source = reader.GetString(4),
        Status = reader.GetString(5),
        StartedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
        CompletedAtUtc = reader.IsDBNull(7) ? null : DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
        Error = reader.IsDBNull(8) ? null : reader.GetString(8),
        VerificationResult = reader.IsDBNull(9) ? null : reader.GetString(9),
        VerificationStatus = reader.GetString(10),
        VerificationLevel = reader.GetInt32(11),
        VerificationConfidence = reader.GetDouble(12),
        ActionResultsJson = reader.GetString(13)
    };
}
