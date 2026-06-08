using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AIMemoryRepository : IAIMemoryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AIMemoryRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(AIMemoryEntity memory, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AIMemory (MemoryKind, Key, ContentJson, CreatedAtUtc, UpdatedAtUtc)
            VALUES ($kind, $key, $json, $created, $updated)
            ON CONFLICT(MemoryKind, Key) DO UPDATE SET
                ContentJson = excluded.ContentJson,
                UpdatedAtUtc = excluded.UpdatedAtUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$kind", memory.MemoryKind);
        command.Parameters.AddWithValue("$key", memory.Key);
        command.Parameters.AddWithValue("$json", memory.ContentJson);
        command.Parameters.AddWithValue("$created", memory.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", memory.UpdatedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<AIMemoryEntity?> GetByKindAndKeyAsync(string memoryKind, string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, MemoryKind, Key, ContentJson, CreatedAtUtc, UpdatedAtUtc FROM AIMemory WHERE MemoryKind = $kind AND Key = $key LIMIT 1;";
        command.Parameters.AddWithValue("$kind", memoryKind);
        command.Parameters.AddWithValue("$key", key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;
        return new AIMemoryEntity
        {
            Id = reader.GetInt64(0),
            MemoryKind = reader.GetString(1),
            Key = reader.GetString(2),
            ContentJson = reader.GetString(3),
            CreatedAtUtc = DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
        };
    }

    public async Task<IReadOnlyList<AIMemoryEntity>> GetByKindAsync(string memoryKind, int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, MemoryKind, Key, ContentJson, CreatedAtUtc, UpdatedAtUtc FROM AIMemory WHERE MemoryKind = $kind ORDER BY UpdatedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$kind", memoryKind);
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<AIMemoryEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AIMemoryEntity
            {
                Id = reader.GetInt64(0),
                MemoryKind = reader.GetString(1),
                Key = reader.GetString(2),
                ContentJson = reader.GetString(3),
                CreatedAtUtc = DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind),
                UpdatedAtUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
