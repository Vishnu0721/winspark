using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class MeetingInsightRepository : IMeetingInsightRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public MeetingInsightRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(MeetingInsightEntity insight, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO MeetingInsights (InsightId, AgentId, Title, Platform, ScheduledAtUtc, Status, InsightType, Description, Confidence, GeneratedAtUtc)
            VALUES ($id, $agentId, $title, $platform, $scheduled, $status, $type, $desc, $confidence, $generated)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", insight.InsightId);
        command.Parameters.AddWithValue("$agentId", insight.AgentId);
        command.Parameters.AddWithValue("$title", insight.Title);
        command.Parameters.AddWithValue("$platform", insight.Platform);
        command.Parameters.AddWithValue("$scheduled", insight.ScheduledAtUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$status", insight.Status);
        command.Parameters.AddWithValue("$type", insight.InsightType);
        command.Parameters.AddWithValue("$desc", insight.Description);
        command.Parameters.AddWithValue("$confidence", insight.Confidence);
        command.Parameters.AddWithValue("$generated", insight.GeneratedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<MeetingInsightEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, InsightId, AgentId, Title, Platform, ScheduledAtUtc, Status, InsightType, Description, Confidence, GeneratedAtUtc FROM MeetingInsights ORDER BY GeneratedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MeetingInsightEntity>> GetUpcomingAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, InsightId, AgentId, Title, Platform, ScheduledAtUtc, Status, InsightType, Description, Confidence, GeneratedAtUtc FROM MeetingInsights WHERE InsightType IN ('Upcoming', 'Recommendation') ORDER BY GeneratedAtUtc DESC LIMIT 20;";
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<MeetingInsightEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<MeetingInsightEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(Map(reader));
        return list;
    }

    private static MeetingInsightEntity Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), InsightId = r.GetString(1), AgentId = r.GetString(2), Title = r.GetString(3),
        Platform = r.GetString(4),
        ScheduledAtUtc = r.IsDBNull(5) ? null : DateTime.Parse(r.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind),
        Status = r.GetString(6), InsightType = r.GetString(7), Description = r.GetString(8),
        Confidence = r.GetDouble(9),
        GeneratedAtUtc = DateTime.Parse(r.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
