using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class WorkflowPatternRepository : IWorkflowPatternRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public WorkflowPatternRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task InsertAsync(WorkflowPatternEntity pattern, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO WorkflowPatterns (PatternKey, ProcessName, WindowTitle, SequenceIndex, OccurredAtUtc) VALUES ($key, $proc, $title, $idx, $at);";
        command.Parameters.AddWithValue("$key", pattern.PatternKey);
        command.Parameters.AddWithValue("$proc", pattern.ProcessName);
        command.Parameters.AddWithValue("$title", (object?)pattern.WindowTitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$idx", pattern.SequenceIndex);
        command.Parameters.AddWithValue("$at", pattern.OccurredAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WorkflowPatternEntity>> GetRecentAsync(int limit = 200, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, PatternKey, ProcessName, WindowTitle, SequenceIndex, OccurredAtUtc FROM WorkflowPatterns ORDER BY OccurredAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<WorkflowPatternEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WorkflowPatternEntity
            {
                Id = reader.GetInt64(0), PatternKey = reader.GetString(1), ProcessName = reader.GetString(2),
                WindowTitle = reader.IsDBNull(3) ? null : reader.GetString(3), SequenceIndex = (int)reader.GetInt64(4),
                OccurredAtUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task PruneOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM WorkflowPatterns WHERE OccurredAtUtc < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", cutoffUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
