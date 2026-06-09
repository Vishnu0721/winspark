using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class DetectedWorkflowRepository : IDetectedWorkflowRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public DetectedWorkflowRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(DetectedWorkflowEntity workflow, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO DetectedWorkflows (WorkflowId, Name, StepsJson, OccurrenceCount, Confidence, SuggestedAutomationJson, LastDetectedAtUtc, FirstDetectedAtUtc)
            VALUES ($id, $name, $steps, $count, $conf, $auto, $last, $first)
            ON CONFLICT(WorkflowId) DO UPDATE SET OccurrenceCount=excluded.OccurrenceCount, Confidence=excluded.Confidence, LastDetectedAtUtc=excluded.LastDetectedAtUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", workflow.WorkflowId);
        command.Parameters.AddWithValue("$name", workflow.Name);
        command.Parameters.AddWithValue("$steps", workflow.StepsJson);
        command.Parameters.AddWithValue("$count", workflow.OccurrenceCount);
        command.Parameters.AddWithValue("$conf", workflow.Confidence);
        command.Parameters.AddWithValue("$auto", (object?)workflow.SuggestedAutomationJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$last", workflow.LastDetectedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$first", workflow.FirstDetectedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<DetectedWorkflowEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, WorkflowId, Name, StepsJson, OccurrenceCount, Confidence, SuggestedAutomationJson, LastDetectedAtUtc, FirstDetectedAtUtc FROM DetectedWorkflows ORDER BY LastDetectedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<DetectedWorkflowEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new DetectedWorkflowEntity
            {
                Id = reader.GetInt64(0), WorkflowId = reader.GetString(1), Name = reader.GetString(2), StepsJson = reader.GetString(3),
                OccurrenceCount = (int)reader.GetInt64(4), Confidence = reader.GetDouble(5),
                SuggestedAutomationJson = reader.IsDBNull(6) ? null : reader.GetString(6),
                LastDetectedAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
                FirstDetectedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task<DetectedWorkflowEntity?> GetByWorkflowIdAsync(string workflowId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, WorkflowId, Name, StepsJson, OccurrenceCount, Confidence, SuggestedAutomationJson, LastDetectedAtUtc, FirstDetectedAtUtc FROM DetectedWorkflows WHERE WorkflowId=$id LIMIT 1;";
        command.Parameters.AddWithValue("$id", workflowId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;
        return new DetectedWorkflowEntity
        {
            Id = reader.GetInt64(0), WorkflowId = reader.GetString(1), Name = reader.GetString(2), StepsJson = reader.GetString(3),
            OccurrenceCount = (int)reader.GetInt64(4), Confidence = reader.GetDouble(5),
            SuggestedAutomationJson = reader.IsDBNull(6) ? null : reader.GetString(6),
            LastDetectedAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
            FirstDetectedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind)
        };
    }
}
