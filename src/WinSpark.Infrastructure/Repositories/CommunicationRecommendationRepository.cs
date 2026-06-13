using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class CommunicationRecommendationRepository : ICommunicationRecommendationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public CommunicationRecommendationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(CommunicationRecommendationEntity recommendation, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO CommunicationRecommendations (RecommendationId, AgentId, Category, Title, Description, Confidence, IsDismissed, GeneratedAtUtc)
            VALUES ($id, $agentId, $category, $title, $desc, $confidence, $dismissed, $generated);
            SELECT Id FROM CommunicationRecommendations WHERE RecommendationId=$id;
            """;
        command.Parameters.AddWithValue("$id", recommendation.RecommendationId);
        command.Parameters.AddWithValue("$agentId", recommendation.AgentId);
        command.Parameters.AddWithValue("$category", recommendation.Category);
        command.Parameters.AddWithValue("$title", recommendation.Title);
        command.Parameters.AddWithValue("$desc", recommendation.Description);
        command.Parameters.AddWithValue("$confidence", recommendation.Confidence);
        command.Parameters.AddWithValue("$dismissed", recommendation.IsDismissed ? 1 : 0);
        command.Parameters.AddWithValue("$generated", recommendation.GeneratedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<CommunicationRecommendationEntity>> GetActiveAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, RecommendationId, AgentId, Category, Title, Description, Confidence, IsDismissed, GeneratedAtUtc FROM CommunicationRecommendations WHERE IsDismissed=0 ORDER BY GeneratedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<CommunicationRecommendationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new CommunicationRecommendationEntity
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
        command.CommandText = "UPDATE CommunicationRecommendations SET IsDismissed=1 WHERE RecommendationId=$id;";
        command.Parameters.AddWithValue("$id", recommendationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
