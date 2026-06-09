using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ActionItemRepository : IActionItemRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ActionItemRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(ActionItemEntity actionItem, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ActionItems (ActionItemId, AgentId, SourceConversation, Title, Description, ActionType, DeadlineUtc, RequiresApproval, IsCompleted, ExtractedAtUtc)
            VALUES ($id, $agentId, $source, $title, $desc, $type, $deadline, $approval, $completed, $extracted)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", actionItem.ActionItemId);
        command.Parameters.AddWithValue("$agentId", actionItem.AgentId);
        command.Parameters.AddWithValue("$source", actionItem.SourceConversation);
        command.Parameters.AddWithValue("$title", actionItem.Title);
        command.Parameters.AddWithValue("$desc", actionItem.Description);
        command.Parameters.AddWithValue("$type", actionItem.ActionType);
        command.Parameters.AddWithValue("$deadline", actionItem.DeadlineUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$approval", actionItem.RequiresApproval ? 1 : 0);
        command.Parameters.AddWithValue("$completed", actionItem.IsCompleted ? 1 : 0);
        command.Parameters.AddWithValue("$extracted", actionItem.ExtractedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ActionItemEntity>> GetPendingAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ActionItemId, AgentId, SourceConversation, Title, Description, ActionType, DeadlineUtc, RequiresApproval, IsCompleted, ExtractedAtUtc FROM ActionItems WHERE IsCompleted=0 ORDER BY ExtractedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ActionItemEntity>> GetByAgentAsync(string agentId, int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ActionItemId, AgentId, SourceConversation, Title, Description, ActionType, DeadlineUtc, RequiresApproval, IsCompleted, ExtractedAtUtc FROM ActionItems WHERE AgentId=$agentId ORDER BY ExtractedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$agentId", agentId);
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ActionItemEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<ActionItemEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(Map(reader));
        return list;
    }

    private static ActionItemEntity Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), ActionItemId = r.GetString(1), AgentId = r.GetString(2),
        SourceConversation = r.GetString(3), Title = r.GetString(4), Description = r.GetString(5),
        ActionType = r.GetString(6),
        DeadlineUtc = r.IsDBNull(7) ? null : DateTime.Parse(r.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
        RequiresApproval = r.GetInt64(8) == 1, IsCompleted = r.GetInt64(9) == 1,
        ExtractedAtUtc = DateTime.Parse(r.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
