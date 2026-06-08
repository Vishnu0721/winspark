using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class IntentHistoryRepository : IIntentHistoryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public IntentHistoryRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(IntentHistoryEntity intent, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO IntentHistory (OriginalInput, InterpretedIntent, DraftRuleJson, WasApproved, WasRejected, ProcessedAtUtc)
            VALUES ($input, $interpreted, $draft, 0, 0, $at)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$input", intent.OriginalInput);
        command.Parameters.AddWithValue("$interpreted", intent.InterpretedIntent);
        command.Parameters.AddWithValue("$draft", (object?)intent.DraftRuleJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", intent.ProcessedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<IntentHistoryEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, OriginalInput, InterpretedIntent, DraftRuleJson, WasApproved, WasRejected, ProcessedAtUtc FROM IntentHistory ORDER BY ProcessedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<IntentHistoryEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new IntentHistoryEntity
            {
                Id = reader.GetInt64(0),
                OriginalInput = reader.GetString(1),
                InterpretedIntent = reader.GetString(2),
                DraftRuleJson = reader.IsDBNull(3) ? null : reader.GetString(3),
                WasApproved = reader.GetInt64(4) == 1,
                WasRejected = reader.GetInt64(5) == 1,
                ProcessedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task MarkApprovedAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE IntentHistory SET WasApproved = 1 WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkRejectedAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE IntentHistory SET WasRejected = 1 WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
