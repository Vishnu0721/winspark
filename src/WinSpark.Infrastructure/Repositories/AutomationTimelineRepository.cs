using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AutomationTimelineRepository : IAutomationTimelineRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public AutomationTimelineRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AutomationTimelineEntity entry, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AutomationTimelineEvents (EventId, ExecutionId, RuleId, Stage, Summary, DetailsJson, OccurredAtUtc)
            VALUES ($eid, $execId, $rid, $stage, $summary, $details, $occurred)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$eid", entry.EventId);
        command.Parameters.AddWithValue("$execId", (object?)entry.ExecutionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$rid", entry.RuleId.HasValue ? entry.RuleId.Value : DBNull.Value);
        command.Parameters.AddWithValue("$stage", entry.Stage);
        command.Parameters.AddWithValue("$summary", entry.Summary);
        command.Parameters.AddWithValue("$details", (object?)entry.DetailsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$occurred", entry.OccurredAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<AutomationTimelineEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, EventId, ExecutionId, RuleId, Stage, Summary, DetailsJson, OccurredAtUtc
            FROM AutomationTimelineEvents ORDER BY OccurredAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AutomationTimelineEntity>> GetByExecutionIdAsync(string executionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, EventId, ExecutionId, RuleId, Stage, Summary, DetailsJson, OccurredAtUtc
            FROM AutomationTimelineEvents WHERE ExecutionId=$execId ORDER BY OccurredAtUtc ASC;
            """;
        command.Parameters.AddWithValue("$execId", executionId);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<AutomationTimelineEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<AutomationTimelineEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AutomationTimelineEntity
            {
                Id = reader.GetInt64(0),
                EventId = reader.GetString(1),
                ExecutionId = reader.IsDBNull(2) ? null : reader.GetString(2),
                RuleId = reader.IsDBNull(3) ? null : reader.GetInt64(3),
                Stage = reader.GetString(4),
                Summary = reader.GetString(5),
                DetailsJson = reader.IsDBNull(6) ? null : reader.GetString(6),
                OccurredAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
