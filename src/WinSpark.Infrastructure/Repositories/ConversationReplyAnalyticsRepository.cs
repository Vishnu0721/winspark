using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ConversationReplyAnalyticsRepository : IConversationReplyAnalyticsRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ConversationReplyAnalyticsRepository(SqliteConnectionFactory connectionFactory) =>
        _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(ConversationReplyAnalyticsEntity entity, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ConversationReplyAnalytics (EventId, ChatName, EventType, OriginalReply, FinalReply, LatestMessage, Intent, IsDuplicate, RecordedAtUtc)
            VALUES ($eid, $chat, $type, $orig, $final, $latest, $intent, $dup, $recorded)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$eid", entity.EventId);
        command.Parameters.AddWithValue("$chat", entity.ChatName);
        command.Parameters.AddWithValue("$type", entity.EventType);
        command.Parameters.AddWithValue("$orig", (object?)entity.OriginalReply ?? DBNull.Value);
        command.Parameters.AddWithValue("$final", (object?)entity.FinalReply ?? DBNull.Value);
        command.Parameters.AddWithValue("$latest", (object?)entity.LatestMessage ?? DBNull.Value);
        command.Parameters.AddWithValue("$intent", (object?)entity.Intent ?? DBNull.Value);
        command.Parameters.AddWithValue("$dup", entity.IsDuplicate ? 1 : 0);
        command.Parameters.AddWithValue("$recorded", entity.RecordedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<ConversationReplyAnalyticsSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                SUM(CASE WHEN EventType = 'Generated' THEN 1 ELSE 0 END),
                SUM(CASE WHEN EventType = 'Approved' THEN 1 ELSE 0 END),
                SUM(CASE WHEN EventType = 'Edited' THEN 1 ELSE 0 END),
                SUM(CASE WHEN EventType = 'Rejected' THEN 1 ELSE 0 END),
                SUM(CASE WHEN EventType = 'Duplicate' OR IsDuplicate = 1 THEN 1 ELSE 0 END)
            FROM ConversationReplyAnalytics;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return new ConversationReplyAnalyticsSummary();

        var generated = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
        var approved = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
        var edited = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
        var rejected = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
        var duplicates = reader.IsDBNull(4) ? 0 : reader.GetInt32(4);

        var denom = Math.Max(generated, 1);
        return new ConversationReplyAnalyticsSummary
        {
            TotalGenerated = generated,
            TotalApproved = approved,
            TotalEdited = edited,
            TotalRejected = rejected,
            TotalDuplicates = duplicates,
            ApprovalRate = generated == 0 ? 0 : (double)approved / generated,
            EditRate = generated == 0 ? 0 : (double)edited / generated,
            RejectRate = generated == 0 ? 0 : (double)rejected / generated,
            DuplicateRate = generated == 0 ? 0 : (double)duplicates / generated
        };
    }
}
