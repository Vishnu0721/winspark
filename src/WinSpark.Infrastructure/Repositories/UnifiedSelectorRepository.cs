using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class UnifiedSelectorRepository : IUnifiedSelectorRepository
{
    private const double RetireFailureRateThreshold = 0.8;
    private const int RetireMinimumAttempts = 5;
    private static bool _migrated;

    private readonly SqliteConnectionFactory _connectionFactory;

    public UnifiedSelectorRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task EnsureMigratedAsync(CancellationToken cancellationToken = default)
    {
        if (_migrated)
            return;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO ConnectorSelectors
                (SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount, LastSuccessUtc, LastValidatedUtc, IsActive, CreatedAtUtc)
            SELECT
                SelectorId, 'whatsapp', 'WhatsApp', Purpose, SelectorJson, Confidence, SuccessCount, FailureCount, LastSuccessUtc, LastSuccessUtc, 1, CreatedAtUtc
            FROM WhatsAppSelectors;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        _migrated = true;
    }

    public async Task<IReadOnlyList<UnifiedSelectorRecord>> GetOrderedAsync(
        string connectorId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = purpose is null
            ? """
              SELECT SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount,
                     LastSuccessUtc, LastFailureUtc, LastValidatedUtc, IsActive, CreatedAtUtc
              FROM ConnectorSelectors
              WHERE ConnectorId = $cid AND IsActive = 1
              ORDER BY Confidence DESC, SuccessCount DESC, CreatedAtUtc DESC;
              """
            : """
              SELECT SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount,
                     LastSuccessUtc, LastFailureUtc, LastValidatedUtc, IsActive, CreatedAtUtc
              FROM ConnectorSelectors
              WHERE ConnectorId = $cid AND IsActive = 1 AND Purpose = $purpose
              ORDER BY Confidence DESC, SuccessCount DESC, CreatedAtUtc DESC;
              """;
        command.Parameters.AddWithValue("$cid", connectorId);
        if (purpose is not null)
            command.Parameters.AddWithValue("$purpose", purpose);

        var list = new List<UnifiedSelectorRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(Read(reader));
        return list;
    }

    public async Task<UnifiedSelectorRecord> UpsertAsync(UnifiedSelectorRecord record, CancellationToken cancellationToken = default)
    {
        await EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ConnectorSelectors
                (SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount,
                 LastSuccessUtc, LastFailureUtc, LastValidatedUtc, IsActive, CreatedAtUtc)
            VALUES ($sid, $cid, $proc, $purpose, $json, $conf, $success, $fail, $lastSuccess, $lastFail, $validated, $active, $created)
            ON CONFLICT(SelectorId) DO UPDATE SET
                ConnectorId = excluded.ConnectorId,
                ProcessName = excluded.ProcessName,
                Purpose = excluded.Purpose,
                SelectorJson = excluded.SelectorJson,
                Confidence = excluded.Confidence,
                LastValidatedUtc = excluded.LastValidatedUtc;
            """;
        Bind(command, record);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return record;
    }

    public async Task RecordOutcomeAsync(string selectorId, bool success, CancellationToken cancellationToken = default)
    {
        await EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var entity = await GetBySelectorIdAsync(selectorId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return;

        if (success)
        {
            entity.SuccessCount++;
            entity.LastSuccessUtc = DateTime.UtcNow;
            entity.Confidence = Math.Min(0.99, (entity.SuccessCount + 1.0) / (entity.SuccessCount + entity.FailureCount + 2.0));
        }
        else
        {
            entity.FailureCount++;
            entity.LastFailureUtc = DateTime.UtcNow;
            entity.Confidence = Math.Max(0.05, entity.SuccessCount * 1.0 / (entity.SuccessCount + entity.FailureCount + 2.0));
        }

        var attempts = entity.SuccessCount + entity.FailureCount;
        if (attempts >= RetireMinimumAttempts && entity.FailureCount * 1.0 / attempts >= RetireFailureRateThreshold)
            entity.IsActive = false;

        entity.LastValidatedUtc = DateTime.UtcNow;
        await UpsertAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<UnifiedSelectorRecord>> GetSuggestedReplacementsAsync(
        string connectorId,
        string treeSnapshotJson,
        CancellationToken cancellationToken = default)
    {
        var suggestions = new List<UnifiedSelectorRecord>();
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(treeSnapshotJson) ? "[]" : treeSnapshotJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Task.FromResult<IReadOnlyList<UnifiedSelectorRecord>>(suggestions);

            foreach (var node in doc.RootElement.EnumerateArray())
            {
                var controlType = node.TryGetProperty("controlType", out var ct) ? ct.GetString() ?? "" : "";
                var automationId = node.TryGetProperty("automationId", out var aid) ? aid.GetString() ?? "" : "";
                var name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(automationId) && string.IsNullOrWhiteSpace(name))
                    continue;

                var isInput = controlType.Contains("Edit", StringComparison.OrdinalIgnoreCase) ||
                              controlType.Contains("Document", StringComparison.OrdinalIgnoreCase) ||
                              name.Contains("message", StringComparison.OrdinalIgnoreCase);
                var isMessage = controlType.Contains("Text", StringComparison.OrdinalIgnoreCase) ||
                                controlType.Contains("ListItem", StringComparison.OrdinalIgnoreCase);

                if (!isInput && !isMessage)
                    continue;

                var selector = new UiControlSelector
                {
                    ConnectorId = connectorId,
                    Process = "WhatsApp",
                    ControlType = controlType.Replace("ControlType.", "", StringComparison.OrdinalIgnoreCase),
                    Name = name,
                    AutomationId = automationId,
                    Confidence = 0.45
                };

                suggestions.Add(new UnifiedSelectorRecord
                {
                    ConnectorId = connectorId,
                    ProcessName = "WhatsApp",
                    Purpose = isInput ? "input" : "messages",
                    SelectorJson = JsonSerializer.Serialize(selector),
                    Confidence = selector.Confidence
                });

                if (suggestions.Count >= 5)
                    break;
            }
        }
        catch
        {
            // Ignore malformed tree snapshots.
        }

        return Task.FromResult<IReadOnlyList<UnifiedSelectorRecord>>(suggestions);
    }

    private async Task<UnifiedSelectorRecord?> GetBySelectorIdAsync(string selectorId, CancellationToken cancellationToken)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount,
                   LastSuccessUtc, LastFailureUtc, LastValidatedUtc, IsActive, CreatedAtUtc
            FROM ConnectorSelectors WHERE SelectorId = $sid LIMIT 1;
            """;
        command.Parameters.AddWithValue("$sid", selectorId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    private static UnifiedSelectorRecord Read(SqliteDataReader reader) => new()
    {
        SelectorId = reader.GetString(0),
        ConnectorId = reader.GetString(1),
        ProcessName = reader.GetString(2),
        Purpose = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
        SelectorJson = reader.GetString(4),
        Confidence = reader.GetDouble(5),
        SuccessCount = reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetInt32(6) : 0,
        FailureCount = reader.FieldCount > 7 && !reader.IsDBNull(7) ? reader.GetInt32(7) : 0,
        LastSuccessUtc = reader.FieldCount > 8 && !reader.IsDBNull(8) ? DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind) : null,
        LastFailureUtc = reader.FieldCount > 9 && !reader.IsDBNull(9) ? DateTime.Parse(reader.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind) : null,
        LastValidatedUtc = reader.FieldCount > 10 && !reader.IsDBNull(10) ? DateTime.Parse(reader.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind) : null,
        IsActive = reader.FieldCount <= 11 || reader.IsDBNull(11) || reader.GetInt32(11) != 0,
        CreatedAtUtc = DateTime.Parse(reader.GetString(reader.FieldCount - 1), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };

    private static void Bind(SqliteCommand command, UnifiedSelectorRecord record)
    {
        command.Parameters.AddWithValue("$sid", record.SelectorId);
        command.Parameters.AddWithValue("$cid", record.ConnectorId);
        command.Parameters.AddWithValue("$proc", record.ProcessName);
        command.Parameters.AddWithValue("$purpose", record.Purpose);
        command.Parameters.AddWithValue("$json", record.SelectorJson);
        command.Parameters.AddWithValue("$conf", record.Confidence);
        command.Parameters.AddWithValue("$success", record.SuccessCount);
        command.Parameters.AddWithValue("$fail", record.FailureCount);
        command.Parameters.AddWithValue("$lastSuccess", record.LastSuccessUtc.HasValue ? record.LastSuccessUtc.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$lastFail", record.LastFailureUtc.HasValue ? record.LastFailureUtc.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$validated", record.LastValidatedUtc.HasValue ? record.LastValidatedUtc.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$active", record.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$created", record.CreatedAtUtc.ToString("O"));
    }
}
