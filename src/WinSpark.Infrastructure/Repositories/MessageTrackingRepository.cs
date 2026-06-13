using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class MessageTrackingRepository : IMessageTrackingRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public MessageTrackingRepository(SqliteConnectionFactory connectionFactory) =>
        _connectionFactory = connectionFactory;

    public async Task InsertAsync(MessageTrackingEntity record, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO MessageTrackingRecords
                (TrackingId, ExecutionId, RunId, MessageText, ChatFingerprintJson, SendMethod, SentUtc, VerifiedUtc,
                 VerificationConfidence, ProvenSend, ProvenVerify, EvidenceJson, CreatedAtUtc)
            VALUES ($tid, $eid, $runId, $text, $fp, $method, $sent, $verified, $conf, $provenSend, $provenVerify, $evidence, $created);
            """;
        command.Parameters.AddWithValue("$tid", record.TrackingId);
        command.Parameters.AddWithValue("$eid", record.ExecutionId);
        command.Parameters.AddWithValue("$runId", (object?)record.RunId ?? DBNull.Value);
        command.Parameters.AddWithValue("$text", record.MessageText);
        command.Parameters.AddWithValue("$fp", record.ChatFingerprintJson);
        command.Parameters.AddWithValue("$method", record.SendMethod);
        command.Parameters.AddWithValue("$sent", record.SentUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$verified", record.VerifiedUtc?.ToString("O") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$conf", record.VerificationConfidence);
        command.Parameters.AddWithValue("$provenSend", record.ProvenSend ? 1 : 0);
        command.Parameters.AddWithValue("$provenVerify", record.ProvenVerify ? 1 : 0);
        command.Parameters.AddWithValue("$evidence", record.EvidenceJson);
        command.Parameters.AddWithValue("$created", record.CreatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MessageTrackingEntity>> SearchAsync(string? messageText = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        if (string.IsNullOrWhiteSpace(messageText))
        {
            command.CommandText = "SELECT * FROM MessageTrackingRecords ORDER BY CreatedAtUtc DESC LIMIT $limit;";
        }
        else
        {
            command.CommandText = "SELECT * FROM MessageTrackingRecords WHERE MessageText LIKE $q ORDER BY CreatedAtUtc DESC LIMIT $limit;";
            command.Parameters.AddWithValue("$q", $"%{messageText}%");
        }
        command.Parameters.AddWithValue("$limit", limit);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<MessageTrackingEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default) =>
        SearchAsync(null, limit, cancellationToken);

    private static async Task<IReadOnlyList<MessageTrackingEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<MessageTrackingEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new MessageTrackingEntity
            {
                Id = reader.GetInt64(reader.GetOrdinal("Id")),
                TrackingId = reader.GetString(reader.GetOrdinal("TrackingId")),
                ExecutionId = reader.GetString(reader.GetOrdinal("ExecutionId")),
                RunId = reader.IsDBNull(reader.GetOrdinal("RunId")) ? null : reader.GetString(reader.GetOrdinal("RunId")),
                MessageText = reader.GetString(reader.GetOrdinal("MessageText")),
                ChatFingerprintJson = reader.GetString(reader.GetOrdinal("ChatFingerprintJson")),
                SendMethod = reader.GetString(reader.GetOrdinal("SendMethod")),
                SentUtc = reader.IsDBNull(reader.GetOrdinal("SentUtc")) ? null : DateTime.Parse(reader.GetString(reader.GetOrdinal("SentUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
                VerifiedUtc = reader.IsDBNull(reader.GetOrdinal("VerifiedUtc")) ? null : DateTime.Parse(reader.GetString(reader.GetOrdinal("VerifiedUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
                VerificationConfidence = reader.GetDouble(reader.GetOrdinal("VerificationConfidence")),
                ProvenSend = reader.GetInt64(reader.GetOrdinal("ProvenSend")) == 1,
                ProvenVerify = reader.GetInt64(reader.GetOrdinal("ProvenVerify")) == 1,
                EvidenceJson = reader.GetString(reader.GetOrdinal("EvidenceJson")),
                CreatedAtUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("CreatedAtUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
