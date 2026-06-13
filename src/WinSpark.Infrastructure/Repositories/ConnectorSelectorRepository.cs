using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ConnectorSelectorRepository : IConnectorSelectorRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ConnectorSelectorRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task UpsertAsync(ConnectorSelectorEntity selector, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ConnectorSelectors (SelectorId, ConnectorId, ProcessName, SelectorJson, Confidence, LastValidatedUtc, CreatedAtUtc)
            VALUES ($sid, $cid, $proc, $json, $conf, $validated, $created)
            ON CONFLICT(SelectorId) DO UPDATE SET
                SelectorJson=excluded.SelectorJson,
                Confidence=excluded.Confidence,
                LastValidatedUtc=excluded.LastValidatedUtc;
            """;
        command.Parameters.AddWithValue("$sid", selector.SelectorId);
        command.Parameters.AddWithValue("$cid", selector.ConnectorId);
        command.Parameters.AddWithValue("$proc", selector.ProcessName);
        command.Parameters.AddWithValue("$json", selector.SelectorJson);
        command.Parameters.AddWithValue("$conf", selector.Confidence);
        command.Parameters.AddWithValue("$validated", selector.LastValidatedUtc.HasValue ? selector.LastValidatedUtc.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$created", selector.CreatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConnectorSelectorEntity?> GetBySelectorIdAsync(string selectorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SelectorId, ConnectorId, ProcessName, SelectorJson, Confidence, LastValidatedUtc, CreatedAtUtc FROM ConnectorSelectors WHERE SelectorId=$sid LIMIT 1;";
        command.Parameters.AddWithValue("$sid", selectorId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<ConnectorSelectorEntity>> GetByConnectorIdAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SelectorId, ConnectorId, ProcessName, SelectorJson, Confidence, LastValidatedUtc, CreatedAtUtc FROM ConnectorSelectors WHERE ConnectorId=$cid ORDER BY CreatedAtUtc DESC;";
        command.Parameters.AddWithValue("$cid", connectorId);
        var list = new List<ConnectorSelectorEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(Read(reader));
        return list;
    }

    private static ConnectorSelectorEntity Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        SelectorId = reader.GetString(1),
        ConnectorId = reader.GetString(2),
        ProcessName = reader.GetString(3),
        SelectorJson = reader.GetString(4),
        Confidence = reader.GetDouble(5),
        LastValidatedUtc = reader.IsDBNull(6) ? null : DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
        CreatedAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
