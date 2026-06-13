using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class WorkflowInsightRepository : IWorkflowInsightRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public WorkflowInsightRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(WorkflowInsightEntity insight, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WorkflowInsights (InsightId, Name, Description, Confidence, StepsJson, FirstSeenUtc, LastSeenUtc, Occurrences, AiReasoning)
            VALUES ($id, $name, $desc, $conf, $steps, $first, $last, $occ, $reason)
            ON CONFLICT(InsightId) DO UPDATE SET
                Description=excluded.Description, Confidence=excluded.Confidence, StepsJson=excluded.StepsJson,
                LastSeenUtc=excluded.LastSeenUtc, Occurrences=excluded.Occurrences, AiReasoning=excluded.AiReasoning
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", insight.InsightId);
        command.Parameters.AddWithValue("$name", insight.Name);
        command.Parameters.AddWithValue("$desc", insight.Description);
        command.Parameters.AddWithValue("$conf", insight.Confidence);
        command.Parameters.AddWithValue("$steps", insight.StepsJson);
        command.Parameters.AddWithValue("$first", insight.FirstSeenUtc.ToString("O"));
        command.Parameters.AddWithValue("$last", insight.LastSeenUtc.ToString("O"));
        command.Parameters.AddWithValue("$occ", insight.Occurrences);
        command.Parameters.AddWithValue("$reason", (object?)insight.AiReasoning ?? DBNull.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<WorkflowInsightEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, InsightId, Name, Description, Confidence, StepsJson, FirstSeenUtc, LastSeenUtc, Occurrences, AiReasoning
            FROM WorkflowInsights ORDER BY LastSeenUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<WorkflowInsightEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WorkflowInsightEntity
            {
                Id = reader.GetInt64(0), InsightId = reader.GetString(1), Name = reader.GetString(2),
                Description = reader.GetString(3), Confidence = reader.GetDouble(4), StepsJson = reader.GetString(5),
                FirstSeenUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
                LastSeenUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Occurrences = reader.GetInt32(8),
                AiReasoning = reader.IsDBNull(9) ? null : reader.GetString(9)
            });
        }
        return list;
    }
}
