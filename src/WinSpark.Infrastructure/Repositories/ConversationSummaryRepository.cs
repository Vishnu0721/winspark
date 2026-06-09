using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ConversationSummaryRepository : IConversationSummaryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ConversationSummaryRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(ConversationSummaryEntity summary, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ConversationSummaries (SummaryId, AgentId, ConversationTitle, Platform, Summary, PriorityScore, ActionItemsJson, FollowUpsJson, RisksJson, GeneratedAtUtc)
            VALUES ($id, $agentId, $title, $platform, $summary, $score, $actions, $followUps, $risks, $generated)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", summary.SummaryId);
        command.Parameters.AddWithValue("$agentId", summary.AgentId);
        command.Parameters.AddWithValue("$title", summary.ConversationTitle);
        command.Parameters.AddWithValue("$platform", summary.Platform);
        command.Parameters.AddWithValue("$summary", summary.Summary);
        command.Parameters.AddWithValue("$score", summary.PriorityScore);
        command.Parameters.AddWithValue("$actions", summary.ActionItemsJson);
        command.Parameters.AddWithValue("$followUps", summary.FollowUpsJson);
        command.Parameters.AddWithValue("$risks", summary.RisksJson);
        command.Parameters.AddWithValue("$generated", summary.GeneratedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ConversationSummaryEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SummaryId, AgentId, ConversationTitle, Platform, Summary, PriorityScore, ActionItemsJson, FollowUpsJson, RisksJson, GeneratedAtUtc FROM ConversationSummaries ORDER BY GeneratedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<ConversationSummaryEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ConversationSummaryEntity
            {
                Id = reader.GetInt64(0), SummaryId = reader.GetString(1), AgentId = reader.GetString(2),
                ConversationTitle = reader.GetString(3), Platform = reader.GetString(4), Summary = reader.GetString(5),
                PriorityScore = reader.GetDouble(6), ActionItemsJson = reader.GetString(7),
                FollowUpsJson = reader.GetString(8), RisksJson = reader.GetString(9),
                GeneratedAtUtc = DateTime.Parse(reader.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
