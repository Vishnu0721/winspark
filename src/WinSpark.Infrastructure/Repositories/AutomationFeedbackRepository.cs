using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AutomationFeedbackRepository : IAutomationFeedbackRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public AutomationFeedbackRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AutomationFeedbackEntity feedback, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AutomationFeedback (FeedbackId, FeedbackType, ReferenceId, Summary, DetailsJson, RecordedAtUtc)
            VALUES ($fid, $type, $ref, $summary, $details, $recorded)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$fid", feedback.FeedbackId);
        command.Parameters.AddWithValue("$type", feedback.FeedbackType);
        command.Parameters.AddWithValue("$ref", feedback.ReferenceId);
        command.Parameters.AddWithValue("$summary", feedback.Summary);
        command.Parameters.AddWithValue("$details", (object?)feedback.DetailsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$recorded", feedback.RecordedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<AutomationFeedbackEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, FeedbackId, FeedbackType, ReferenceId, Summary, DetailsJson, RecordedAtUtc
            FROM AutomationFeedback ORDER BY RecordedAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AutomationFeedbackEntity>> GetByTypeAsync(string feedbackType, int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, FeedbackId, FeedbackType, ReferenceId, Summary, DetailsJson, RecordedAtUtc
            FROM AutomationFeedback WHERE FeedbackType=$type ORDER BY RecordedAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$type", feedbackType);
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<AutomationFeedbackEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<AutomationFeedbackEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AutomationFeedbackEntity
            {
                Id = reader.GetInt64(0),
                FeedbackId = reader.GetString(1),
                FeedbackType = reader.GetString(2),
                ReferenceId = reader.GetString(3),
                Summary = reader.GetString(4),
                DetailsJson = reader.IsDBNull(5) ? null : reader.GetString(5),
                RecordedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
