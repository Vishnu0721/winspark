using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class CommunicationContextRepository : ICommunicationContextRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public CommunicationContextRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(CommunicationContextEntity context, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO CommunicationContexts (ContextId, AgentId, Platform, ProcessName, WindowTitle, ConversationTitle, ConversationType, Summary, PropertiesJson, UnreadCount, IsActive, CapturedAtUtc)
            VALUES ($ctxId, $agentId, $platform, $process, $title, $convTitle, $convType, $summary, $props, $unread, $active, $captured)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$ctxId", context.ContextId);
        command.Parameters.AddWithValue("$agentId", context.AgentId);
        command.Parameters.AddWithValue("$platform", context.Platform);
        command.Parameters.AddWithValue("$process", context.ProcessName);
        command.Parameters.AddWithValue("$title", context.WindowTitle);
        command.Parameters.AddWithValue("$convTitle", context.ConversationTitle);
        command.Parameters.AddWithValue("$convType", context.ConversationType);
        command.Parameters.AddWithValue("$summary", context.Summary);
        command.Parameters.AddWithValue("$props", context.PropertiesJson);
        command.Parameters.AddWithValue("$unread", context.UnreadCount);
        command.Parameters.AddWithValue("$active", context.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$captured", context.CapturedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<CommunicationContextEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ContextId, AgentId, Platform, ProcessName, WindowTitle, ConversationTitle, ConversationType, Summary, PropertiesJson, UnreadCount, IsActive, CapturedAtUtc FROM CommunicationContexts ORDER BY CapturedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CommunicationContextEntity>> GetByAgentAsync(string agentId, int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ContextId, AgentId, Platform, ProcessName, WindowTitle, ConversationTitle, ConversationType, Summary, PropertiesJson, UnreadCount, IsActive, CapturedAtUtc FROM CommunicationContexts WHERE AgentId=$agentId ORDER BY CapturedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$agentId", agentId);
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<CommunicationContextEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<CommunicationContextEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(Map(reader));
        return list;
    }

    private static CommunicationContextEntity Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), ContextId = r.GetString(1), AgentId = r.GetString(2), Platform = r.GetString(3),
        ProcessName = r.GetString(4), WindowTitle = r.GetString(5), ConversationTitle = r.GetString(6),
        ConversationType = r.GetString(7), Summary = r.GetString(8), PropertiesJson = r.GetString(9),
        UnreadCount = r.GetInt32(10), IsActive = r.GetInt64(11) == 1,
        CapturedAtUtc = DateTime.Parse(r.GetString(12), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
