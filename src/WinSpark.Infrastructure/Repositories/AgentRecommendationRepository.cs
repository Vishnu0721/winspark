using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AgentRecommendationRepository : IAgentRecommendationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public AgentRecommendationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AgentRecommendationEntity recommendation, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO AgentRecommendations (RecommendationId, AgentId, Category, Title, Description, Confidence, IsDismissed, GeneratedAtUtc)
            VALUES ($id, $agent, $cat, $title, $desc, $conf, 0, $at) RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", recommendation.RecommendationId);
        command.Parameters.AddWithValue("$agent", recommendation.AgentId);
        command.Parameters.AddWithValue("$cat", recommendation.Category);
        command.Parameters.AddWithValue("$title", recommendation.Title);
        command.Parameters.AddWithValue("$desc", recommendation.Description);
        command.Parameters.AddWithValue("$conf", recommendation.Confidence);
        command.Parameters.AddWithValue("$at", recommendation.GeneratedAtUtc.ToString("O"));
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is null ? 0 : Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<AgentRecommendationEntity>> GetActiveAsync(string? agentId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = agentId is null
            ? "SELECT Id, RecommendationId, AgentId, Category, Title, Description, Confidence, IsDismissed, GeneratedAtUtc FROM AgentRecommendations WHERE IsDismissed=0 ORDER BY Confidence DESC LIMIT $limit;"
            : "SELECT Id, RecommendationId, AgentId, Category, Title, Description, Confidence, IsDismissed, GeneratedAtUtc FROM AgentRecommendations WHERE IsDismissed=0 AND AgentId=$agent ORDER BY Confidence DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        if (agentId is not null) command.Parameters.AddWithValue("$agent", agentId);
        var list = new List<AgentRecommendationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AgentRecommendationEntity
            {
                Id = reader.GetInt64(0), RecommendationId = reader.GetString(1), AgentId = reader.GetString(2),
                Category = reader.GetString(3), Title = reader.GetString(4), Description = reader.GetString(5),
                Confidence = reader.GetDouble(6), IsDismissed = reader.GetInt64(7) == 1,
                GeneratedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task DismissAsync(string recommendationId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE AgentRecommendations SET IsDismissed=1 WHERE RecommendationId=$id;";
        command.Parameters.AddWithValue("$id", recommendationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
