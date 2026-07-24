using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class WhatsAppFetchRelayRepository : IWhatsAppFetchRelayRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public WhatsAppFetchRelayRepository(SqliteConnectionFactory connectionFactory) =>
        _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<WhatsAppFetchBindingEntity>> GetBindingsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM WhatsAppFetchBindings ORDER BY CreatedAtUtc, GroupName;";
        return await ReadBindingsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WhatsAppFetchBindingEntity?> GetBindingAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM WhatsAppFetchBindings WHERE BindingId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", bindingId);
        var list = await ReadBindingsAsync(command, cancellationToken).ConfigureAwait(false);
        return list.FirstOrDefault();
    }

    public async Task UpsertBindingAsync(WhatsAppFetchBindingEntity binding, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WhatsAppFetchBindings
                (BindingId, GroupName, FetchUrl, ApiKey, PollIntervalSeconds, IsEnabled,
                 LastFetchUtc, LastFetchState, LastMessageReceivedUtc, LastSendUtc, TotalPolls, TotalSent,
                 LastError, CreatedAtUtc, UpdatedAtUtc)
            VALUES ($id, $group, $url, $key, $poll, $enabled, $lastFetch, $lastState, $lastMsg, $lastSend,
                    $totalPolls, $totalSent, $error, $created, $updated)
            ON CONFLICT(BindingId) DO UPDATE SET
                GroupName = excluded.GroupName,
                FetchUrl = excluded.FetchUrl,
                ApiKey = excluded.ApiKey,
                PollIntervalSeconds = excluded.PollIntervalSeconds,
                IsEnabled = excluded.IsEnabled,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """;
        command.Parameters.AddWithValue("$id", binding.BindingId);
        command.Parameters.AddWithValue("$group", binding.GroupName);
        command.Parameters.AddWithValue("$url", binding.FetchUrl);
        command.Parameters.AddWithValue("$key", binding.ApiKey);
        command.Parameters.AddWithValue("$poll", binding.PollIntervalSeconds);
        command.Parameters.AddWithValue("$enabled", binding.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$lastFetch", binding.LastFetchUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$lastState", binding.LastFetchState);
        command.Parameters.AddWithValue("$lastMsg", binding.LastMessageReceivedUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$lastSend", binding.LastSendUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$totalPolls", binding.TotalPolls);
        command.Parameters.AddWithValue("$totalSent", binding.TotalSent);
        command.Parameters.AddWithValue("$error", binding.LastError);
        command.Parameters.AddWithValue("$created", binding.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteBindingAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM WhatsAppFetchRelayMessages WHERE BindingId = $id; DELETE FROM WhatsAppFetchBindings WHERE BindingId = $id;";
        command.Parameters.AddWithValue("$id", bindingId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateBindingStatusAsync(
        string bindingId,
        string lastFetchState,
        DateTime? lastFetchUtc,
        DateTime? lastSendUtc,
        string lastError,
        CancellationToken cancellationToken = default) =>
        await UpdateBindingStatusAsync(bindingId, lastFetchState, lastFetchUtc, null, lastSendUtc, lastError, cancellationToken)
            .ConfigureAwait(false);

    public async Task UpdateBindingStatusAsync(
        string bindingId,
        string lastFetchState,
        DateTime? lastFetchUtc,
        DateTime? lastMessageReceivedUtc,
        DateTime? lastSendUtc,
        string lastError,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppFetchBindings
            SET LastFetchState = $state,
                LastFetchUtc = COALESCE($fetchUtc, LastFetchUtc),
                LastMessageReceivedUtc = COALESCE($msgUtc, LastMessageReceivedUtc),
                LastSendUtc = CASE WHEN $state = 'send-failed' THEN NULL ELSE COALESCE($sendUtc, LastSendUtc) END,
                LastError = $error,
                UpdatedAtUtc = $updated
            WHERE BindingId = $id;
            """;
        command.Parameters.AddWithValue("$id", bindingId);
        command.Parameters.AddWithValue("$state", lastFetchState);
        command.Parameters.AddWithValue("$fetchUtc", lastFetchUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$msgUtc", lastMessageReceivedUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$sendUtc", lastSendUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$error", lastError);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task IncrementBindingPollCountAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppFetchBindings
            SET TotalPolls = TotalPolls + 1, UpdatedAtUtc = $updated
            WHERE BindingId = $id;
            """;
        command.Parameters.AddWithValue("$id", bindingId);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task IncrementBindingSentCountAsync(string bindingId, DateTime sentUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppFetchBindings
            SET TotalSent = TotalSent + 1, LastSendUtc = $sent, UpdatedAtUtc = $updated
            WHERE BindingId = $id;
            """;
        command.Parameters.AddWithValue("$id", bindingId);
        command.Parameters.AddWithValue("$sent", sentUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetBindingEnabledAsync(string bindingId, bool enabled, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE WhatsAppFetchBindings SET IsEnabled = $enabled, UpdatedAtUtc = $updated WHERE BindingId = $id;";
        command.Parameters.AddWithValue("$id", bindingId);
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task InsertMessageAsync(WhatsAppFetchRelayMessageEntity message, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WhatsAppFetchRelayMessages
                (MessageId, BindingId, ExternalId, MessageText, ContentHash, State, FetchUtc, SentUtc,
                 NextRetryUtc, ParseStrategy, LastError, AttemptCount)
            VALUES ($id, $binding, $external, $text, $hash, $state, $fetch, $sent, $retry, $strategy, $error, $attempts);
            """;
        BindMessage(command, message);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateMessageAsync(WhatsAppFetchRelayMessageEntity message, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppFetchRelayMessages
            SET State = $state, SentUtc = $sent, NextRetryUtc = $retry, ParseStrategy = $strategy,
                LastError = $error, AttemptCount = $attempts, MessageText = $text
            WHERE MessageId = $id;
            """;
        BindMessage(command, message);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRetryableMessagesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM WhatsAppFetchRelayMessages
            WHERE AttemptCount < $maxAttempts
              AND (
                    (State IN (3, 4) AND (NextRetryUtc IS NULL OR NextRetryUtc <= $now))
                 OR (State = 1 AND NextRetryUtc IS NOT NULL AND NextRetryUtc <= $now)
                 OR (State = 1 AND NextRetryUtc IS NULL AND FetchUtc <= $staleBefore)
              )
            ORDER BY FetchUtc ASC;
            """;
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue(
            "$staleBefore",
            DateTime.UtcNow.AddSeconds(-FetchWebhookDefaults.SendingStaleSeconds).ToString("O"));
        command.Parameters.AddWithValue("$maxAttempts", FetchWebhookDefaults.MaxSendAttempts);
        return await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetStaleSendingMessagesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM WhatsAppFetchRelayMessages
            WHERE State = 1
              AND (
                    (NextRetryUtc IS NOT NULL AND NextRetryUtc <= $now)
                 OR (NextRetryUtc IS NULL AND FetchUtc <= $staleBefore)
              )
            ORDER BY FetchUtc ASC;
            """;
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue(
            "$staleBefore",
            DateTime.UtcNow.AddSeconds(-FetchWebhookDefaults.SendingStaleSeconds).ToString("O"));
        return await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetSendingMessagesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM WhatsAppFetchRelayMessages
            WHERE State = 1
            ORDER BY FetchUtc ASC;
            """;
        return await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetOrphanedPendingMessagesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // Pending left after crash: old enough that an in-flight poll is unlikely still running.
        command.CommandText = """
            SELECT * FROM WhatsAppFetchRelayMessages
            WHERE State = 0
              AND AttemptCount < $maxAttempts
              AND FetchUtc <= $staleBefore
            ORDER BY FetchUtc ASC;
            """;
        command.Parameters.AddWithValue(
            "$staleBefore",
            DateTime.UtcNow.AddSeconds(-FetchWebhookDefaults.SendingStaleSeconds).ToString("O"));
        command.Parameters.AddWithValue("$maxAttempts", FetchWebhookDefaults.MaxSendAttempts);
        return await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> WasMessageAlreadyHandledAsync(string bindingId, string? externalId, string contentHash, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        if (!string.IsNullOrWhiteSpace(externalId))
        {
            command.CommandText = """
                SELECT 1 FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ExternalId = $external AND State = 2
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$external", externalId);
        }
        else
        {
            command.CommandText = """
                SELECT 1 FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ContentHash = $hash AND State = 2
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$hash", contentHash);
        }

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<bool> HasInFlightMessageAsync(string bindingId, string? externalId, string contentHash, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        if (!string.IsNullOrWhiteSpace(externalId))
        {
            command.CommandText = """
                SELECT 1 FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ExternalId = $external AND State IN (0, 1)
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$external", externalId);
        }
        else
        {
            command.CommandText = """
                SELECT 1 FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ContentHash = $hash AND State IN (0, 1)
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$hash", contentHash);
        }

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<WhatsAppFetchRelayMessageEntity?> FindMessageAsync(
        string bindingId,
        string? externalId,
        string contentHash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        if (!string.IsNullOrWhiteSpace(externalId))
        {
            command.CommandText = """
                SELECT * FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ExternalId = $external
                ORDER BY FetchUtc DESC
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$external", externalId);
        }
        else
        {
            command.CommandText = """
                SELECT * FROM WhatsAppFetchRelayMessages
                WHERE BindingId = $binding AND ContentHash = $hash
                ORDER BY FetchUtc DESC
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$binding", bindingId);
            command.Parameters.AddWithValue("$hash", contentHash);
        }

        var list = await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
        return list.FirstOrDefault();
    }

    public async Task<WhatsAppFetchRelayMessageEntity?> GetMessageByIdAsync(
        string messageId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM WhatsAppFetchRelayMessages WHERE MessageId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", messageId);
        var list = await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
        return list.FirstOrDefault();
    }

    public async Task ResetMessageForRetryAsync(string messageId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppFetchRelayMessages
            SET State = $state, SentUtc = NULL, LastError = ''
            WHERE MessageId = $id;
            """;
        command.Parameters.AddWithValue("$id", messageId);
        command.Parameters.AddWithValue("$state", (int)WhatsAppFetchRelayMessageState.Pending);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRecentMessagesAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT m.* FROM WhatsAppFetchRelayMessages m
            ORDER BY m.FetchUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Max(1, limit));
        return await ReadMessagesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public static string ComputeContentHash(string messageText)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(messageText.Trim()));
        return Convert.ToHexString(bytes);
    }

    private static void BindMessage(SqliteCommand command, WhatsAppFetchRelayMessageEntity message)
    {
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$id", message.MessageId);
        command.Parameters.AddWithValue("$binding", message.BindingId);
        command.Parameters.AddWithValue("$external", (object?)message.ExternalId ?? DBNull.Value);
        command.Parameters.AddWithValue("$text", message.MessageText);
        command.Parameters.AddWithValue("$hash", message.ContentHash);
        command.Parameters.AddWithValue("$state", (int)message.State);
        command.Parameters.AddWithValue("$fetch", message.FetchUtc.ToString("O"));
        command.Parameters.AddWithValue("$sent", message.SentUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$retry", message.NextRetryUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$strategy", message.ParseStrategy);
        command.Parameters.AddWithValue("$error", message.LastError);
        command.Parameters.AddWithValue("$attempts", message.AttemptCount);
    }

    private static async Task<IReadOnlyList<WhatsAppFetchBindingEntity>> ReadBindingsAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<WhatsAppFetchBindingEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WhatsAppFetchBindingEntity
            {
                BindingId = reader.GetString(reader.GetOrdinal("BindingId")),
                GroupName = reader.GetString(reader.GetOrdinal("GroupName")),
                FetchUrl = reader.GetString(reader.GetOrdinal("FetchUrl")),
                ApiKey = reader.GetString(reader.GetOrdinal("ApiKey")),
                PollIntervalSeconds = reader.GetInt32(reader.GetOrdinal("PollIntervalSeconds")),
                IsEnabled = reader.GetInt64(reader.GetOrdinal("IsEnabled")) == 1,
                LastFetchUtc = ReadNullableDateTime(reader, "LastFetchUtc"),
                LastFetchState = reader.GetString(reader.GetOrdinal("LastFetchState")),
                LastMessageReceivedUtc = TryReadNullableDateTime(reader, "LastMessageReceivedUtc"),
                LastSendUtc = ReadNullableDateTime(reader, "LastSendUtc"),
                TotalPolls = TryReadInt32(reader, "TotalPolls"),
                TotalSent = TryReadInt32(reader, "TotalSent"),
                LastError = reader.GetString(reader.GetOrdinal("LastError")),
                CreatedAtUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("CreatedAtUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
                UpdatedAtUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("UpdatedAtUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }

        return list;
    }

    private static async Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> ReadMessagesAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<WhatsAppFetchRelayMessageEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WhatsAppFetchRelayMessageEntity
            {
                MessageId = reader.GetString(reader.GetOrdinal("MessageId")),
                BindingId = reader.GetString(reader.GetOrdinal("BindingId")),
                ExternalId = reader.IsDBNull(reader.GetOrdinal("ExternalId")) ? null : reader.GetString(reader.GetOrdinal("ExternalId")),
                MessageText = reader.GetString(reader.GetOrdinal("MessageText")),
                ContentHash = reader.GetString(reader.GetOrdinal("ContentHash")),
                State = (WhatsAppFetchRelayMessageState)reader.GetInt32(reader.GetOrdinal("State")),
                FetchUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("FetchUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
                SentUtc = ReadNullableDateTime(reader, "SentUtc"),
                NextRetryUtc = TryReadNullableDateTime(reader, "NextRetryUtc"),
                ParseStrategy = TryReadString(reader, "ParseStrategy"),
                LastError = reader.GetString(reader.GetOrdinal("LastError")),
                AttemptCount = reader.GetInt32(reader.GetOrdinal("AttemptCount"))
            });
        }

        return list;
    }

    private static DateTime? ReadNullableDateTime(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : DateTime.Parse(reader.GetString(ordinal), null, System.Globalization.DateTimeStyles.RoundtripKind);
    }

    private static DateTime? TryReadNullableDateTime(SqliteDataReader reader, string column)
    {
        try
        {
            var ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal)
                ? null
                : DateTime.Parse(reader.GetString(ordinal), null, System.Globalization.DateTimeStyles.RoundtripKind);
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static int TryReadInt32(SqliteDataReader reader, string column)
    {
        try
        {
            var ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? 0 : reader.GetInt32(ordinal);
        }
        catch (IndexOutOfRangeException)
        {
            return 0;
        }
    }

    private static string TryReadString(SqliteDataReader reader, string column)
    {
        try
        {
            var ordinal = reader.GetOrdinal(column);
            return reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);
        }
        catch (IndexOutOfRangeException)
        {
            return string.Empty;
        }
    }
}
