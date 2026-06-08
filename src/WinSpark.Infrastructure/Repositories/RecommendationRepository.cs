using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class RecommendationRepository : IRecommendationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public RecommendationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(RecommendationEntity recommendation, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Recommendations (RecommendationId, Category, Title, Description, Confidence, SuggestedRuleJson, IsDismissed, IsAccepted, GeneratedAtUtc)
            VALUES ($id, $cat, $title, $desc, $conf, $rule, 0, 0, $at)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", recommendation.RecommendationId);
        command.Parameters.AddWithValue("$cat", recommendation.Category);
        command.Parameters.AddWithValue("$title", recommendation.Title);
        command.Parameters.AddWithValue("$desc", recommendation.Description);
        command.Parameters.AddWithValue("$conf", recommendation.Confidence);
        command.Parameters.AddWithValue("$rule", (object?)recommendation.SuggestedRuleJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", recommendation.GeneratedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<RecommendationEntity>> GetActiveAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, RecommendationId, Category, Title, Description, Confidence, SuggestedRuleJson, IsDismissed, IsAccepted, GeneratedAtUtc
            FROM Recommendations WHERE IsDismissed = 0 ORDER BY Confidence DESC, GeneratedAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task DismissAsync(string recommendationId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Recommendations SET IsDismissed = 1 WHERE RecommendationId = $id;";
        command.Parameters.AddWithValue("$id", recommendationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AcceptAsync(string recommendationId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Recommendations SET IsAccepted = 1 WHERE RecommendationId = $id;";
        command.Parameters.AddWithValue("$id", recommendationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<RecommendationEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<RecommendationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new RecommendationEntity
            {
                Id = reader.GetInt64(0),
                RecommendationId = reader.GetString(1),
                Category = reader.GetString(2),
                Title = reader.GetString(3),
                Description = reader.GetString(4),
                Confidence = reader.GetDouble(5),
                SuggestedRuleJson = reader.IsDBNull(6) ? null : reader.GetString(6),
                IsDismissed = reader.GetInt64(7) == 1,
                IsAccepted = reader.GetInt64(8) == 1,
                GeneratedAtUtc = DateTime.Parse(reader.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
