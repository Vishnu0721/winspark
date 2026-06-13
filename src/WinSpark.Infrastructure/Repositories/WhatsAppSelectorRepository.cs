using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class WhatsAppSelectorRepository : IWhatsAppSelectorRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public WhatsAppSelectorRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<WhatsAppSelectorRecord>> GetByPurposeAsync(string purpose, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SelectorId, Purpose, SelectorJson, WhatsAppVersion, SuccessCount, FailureCount, LastSuccessUtc, Confidence, CreatedAtUtc
            FROM WhatsAppSelectors WHERE Purpose = $purpose
            ORDER BY Confidence DESC, SuccessCount DESC;
            """;
        command.Parameters.AddWithValue("$purpose", purpose);
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertAsync(WhatsAppSelectorRecord record, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WhatsAppSelectors (SelectorId, Purpose, SelectorJson, WhatsAppVersion, SuccessCount, FailureCount, LastSuccessUtc, Confidence, CreatedAtUtc)
            VALUES ($id, $purpose, $json, $ver, $success, $fail, $last, $conf, $created)
            ON CONFLICT(SelectorId) DO UPDATE SET
                SelectorJson = $json, WhatsAppVersion = $ver, Confidence = $conf;
            """;
        Bind(command, record);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordSuccessAsync(string selectorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppSelectors SET
                SuccessCount = SuccessCount + 1,
                LastSuccessUtc = $now,
                Confidence = MIN(0.99, (SuccessCount + 1.0) / (SuccessCount + FailureCount + 2.0))
            WHERE SelectorId = $id;
            """;
        command.Parameters.AddWithValue("$id", selectorId);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordFailureAsync(string selectorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE WhatsAppSelectors SET
                FailureCount = FailureCount + 1,
                Confidence = MAX(0.05, (SuccessCount + 0.0) / (SuccessCount + FailureCount + 2.0))
            WHERE SelectorId = $id;
            """;
        command.Parameters.AddWithValue("$id", selectorId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SeedDefaultsIfEmptyAsync(string whatsAppVersion, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var countCmd = connection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM WhatsAppSelectors;";
        var count = Convert.ToInt64(await countCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        if (count > 0)
            return;

        var defaults = new[]
        {
            new UiControlSelector { ControlType = "Edit", Name = "Type a message", ConnectorId = "whatsapp" },
            new UiControlSelector { ControlType = "Document", Name = "message", ConnectorId = "whatsapp" },
            new UiControlSelector { ControlType = "Edit", AutomationId = "messageInput", ConnectorId = "whatsapp" }
        };

        foreach (var (purpose, selector) in new[] { ("input", defaults[0]), ("input", defaults[1]), ("messages", defaults[2]) })
        {
            await UpsertAsync(new WhatsAppSelectorRecord
            {
                Purpose = purpose,
                SelectorJson = JsonSerializer.Serialize(selector),
                WhatsAppVersion = whatsAppVersion,
                Confidence = 0.5
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void Bind(SqliteCommand command, WhatsAppSelectorRecord record)
    {
        command.Parameters.AddWithValue("$id", record.SelectorId);
        command.Parameters.AddWithValue("$purpose", record.Purpose);
        command.Parameters.AddWithValue("$json", record.SelectorJson);
        command.Parameters.AddWithValue("$ver", record.WhatsAppVersion);
        command.Parameters.AddWithValue("$success", record.SuccessCount);
        command.Parameters.AddWithValue("$fail", record.FailureCount);
        command.Parameters.AddWithValue("$last", (object?)record.LastSuccessUtc?.ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("$conf", record.Confidence);
        command.Parameters.AddWithValue("$created", record.CreatedAtUtc.ToString("O"));
    }

    private static async Task<IReadOnlyList<WhatsAppSelectorRecord>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<WhatsAppSelectorRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WhatsAppSelectorRecord
            {
                SelectorId = reader.GetString(0),
                Purpose = reader.GetString(1),
                SelectorJson = reader.GetString(2),
                WhatsAppVersion = reader.GetString(3),
                SuccessCount = reader.GetInt32(4),
                FailureCount = reader.GetInt32(5),
                LastSuccessUtc = reader.IsDBNull(6) ? null : DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Confidence = reader.GetDouble(7),
                CreatedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
