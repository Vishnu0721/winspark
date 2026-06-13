using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ConnectorValidationRepository : IConnectorValidationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ConnectorValidationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task InsertAsync(ConnectorValidationResultEntity result, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ConnectorValidationResults (ResultId, ConnectorId, TestName, Success, FailureReason, ExecutionTimeMs, StepStatus, SelectorUsed, StrategyUsed, RunId, EvidenceJson, ProvenSuccess, ClaimedSuccess, RanAtUtc)
            VALUES ($rid, $cid, $test, $success, $reason, $ms, $status, $selector, $strategy, $runId, $evidence, $proven, $claimed, $ran);
            """;
        command.Parameters.AddWithValue("$rid", result.ResultId);
        command.Parameters.AddWithValue("$cid", result.ConnectorId);
        command.Parameters.AddWithValue("$test", result.TestName);
        command.Parameters.AddWithValue("$success", result.Success ? 1 : 0);
        command.Parameters.AddWithValue("$reason", (object?)result.FailureReason ?? DBNull.Value);
        command.Parameters.AddWithValue("$ms", result.ExecutionTimeMs);
        command.Parameters.AddWithValue("$status", result.StepStatus);
        command.Parameters.AddWithValue("$selector", (object?)result.SelectorUsed ?? DBNull.Value);
        command.Parameters.AddWithValue("$strategy", (object?)result.StrategyUsed ?? DBNull.Value);
        command.Parameters.AddWithValue("$runId", (object?)result.RunId ?? DBNull.Value);
        command.Parameters.AddWithValue("$evidence", (object?)result.EvidenceJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$proven", result.ProvenSuccess ? 1 : 0);
        command.Parameters.AddWithValue("$claimed", result.ClaimedSuccess ? 1 : 0);
        command.Parameters.AddWithValue("$ran", result.RanAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConnectorValidationResultEntity>> GetRecentAsync(string? connectorId = null, int limit = 200, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = string.IsNullOrWhiteSpace(connectorId)
            ? "SELECT Id, ResultId, ConnectorId, TestName, Success, FailureReason, ExecutionTimeMs, StepStatus, SelectorUsed, StrategyUsed, RunId, EvidenceJson, ProvenSuccess, ClaimedSuccess, RanAtUtc FROM ConnectorValidationResults ORDER BY RanAtUtc DESC LIMIT $limit;"
            : "SELECT Id, ResultId, ConnectorId, TestName, Success, FailureReason, ExecutionTimeMs, StepStatus, SelectorUsed, StrategyUsed, RunId, EvidenceJson, ProvenSuccess, ClaimedSuccess, RanAtUtc FROM ConnectorValidationResults WHERE ConnectorId=$cid ORDER BY RanAtUtc DESC LIMIT $limit;";
        if (!string.IsNullOrWhiteSpace(connectorId))
            command.Parameters.AddWithValue("$cid", connectorId);
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConnectorValidationResultEntity>> GetByRunIdAsync(string runId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ResultId, ConnectorId, TestName, Success, FailureReason, ExecutionTimeMs, StepStatus, SelectorUsed, StrategyUsed, RunId, EvidenceJson, ProvenSuccess, ClaimedSuccess, RanAtUtc
            FROM ConnectorValidationResults WHERE RunId = $runId ORDER BY Id ASC;
            """;
        command.Parameters.AddWithValue("$runId", runId);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ConnectorValidationResultEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<ConnectorValidationResultEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ConnectorValidationResultEntity
            {
                Id = reader.GetInt64(0),
                ResultId = reader.GetString(1),
                ConnectorId = reader.GetString(2),
                TestName = reader.GetString(3),
                Success = reader.GetInt64(4) == 1,
                FailureReason = reader.IsDBNull(5) ? null : reader.GetString(5),
                ExecutionTimeMs = reader.GetDouble(6),
                StepStatus = reader.IsDBNull(7) ? "Pass" : reader.GetString(7),
                SelectorUsed = reader.IsDBNull(8) ? null : reader.GetString(8),
                StrategyUsed = reader.IsDBNull(9) ? null : reader.GetString(9),
                RunId = reader.IsDBNull(10) ? null : reader.GetString(10),
                EvidenceJson = reader.FieldCount > 11 && !reader.IsDBNull(11) ? reader.GetString(11) : null,
                ProvenSuccess = reader.FieldCount > 12 && reader.GetInt64(12) == 1,
                ClaimedSuccess = reader.FieldCount > 13 && reader.GetInt64(13) == 1,
                RanAtUtc = DateTime.Parse(reader.GetString(14), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
