using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AIConversationRepository : IAIConversationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AIConversationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AIConversationEntity conversation, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AIConversations (SessionId, Role, Content, ProviderId, Model, CreatedAtUtc)
            VALUES ($session, $role, $content, $provider, $model, $at)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$session", conversation.SessionId);
        command.Parameters.AddWithValue("$role", conversation.Role);
        command.Parameters.AddWithValue("$content", conversation.Content);
        command.Parameters.AddWithValue("$provider", conversation.ProviderId);
        command.Parameters.AddWithValue("$model", conversation.Model);
        command.Parameters.AddWithValue("$at", conversation.CreatedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<AIConversationEntity>> GetBySessionAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, Role, Content, ProviderId, Model, CreatedAtUtc FROM AIConversations WHERE SessionId = $session ORDER BY CreatedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<AIConversationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AIConversationEntity
            {
                Id = reader.GetInt64(0),
                SessionId = reader.GetString(1),
                Role = reader.GetString(2),
                Content = reader.GetString(3),
                ProviderId = reader.GetString(4),
                Model = reader.GetString(5),
                CreatedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM AIConversations WHERE SessionId = $session;";
        command.Parameters.AddWithValue("$session", sessionId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
