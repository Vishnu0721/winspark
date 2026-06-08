using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ContextSnapshotRepository : IContextSnapshotRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ContextSnapshotRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(ContextSnapshotEntity snapshot, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ContextSnapshots (SnapshotId, ContextJson, Summary, ActiveProcessName, CapturedAtUtc)
            VALUES ($id, $json, $summary, $process, $at)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", snapshot.SnapshotId);
        command.Parameters.AddWithValue("$json", snapshot.ContextJson);
        command.Parameters.AddWithValue("$summary", snapshot.Summary);
        command.Parameters.AddWithValue("$process", snapshot.ActiveProcessName);
        command.Parameters.AddWithValue("$at", snapshot.CapturedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ContextSnapshotEntity>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SnapshotId, ContextJson, Summary, ActiveProcessName, CapturedAtUtc FROM ContextSnapshots ORDER BY CapturedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<ContextSnapshotEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ContextSnapshotEntity
            {
                Id = reader.GetInt64(0),
                SnapshotId = reader.GetString(1),
                ContextJson = reader.GetString(2),
                Summary = reader.GetString(3),
                ActiveProcessName = reader.GetString(4),
                CapturedAtUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task<ContextSnapshotEntity?> GetBySnapshotIdAsync(string snapshotId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SnapshotId, ContextJson, Summary, ActiveProcessName, CapturedAtUtc FROM ContextSnapshots WHERE SnapshotId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", snapshotId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;
        return new ContextSnapshotEntity
        {
            Id = reader.GetInt64(0),
            SnapshotId = reader.GetString(1),
            ContextJson = reader.GetString(2),
            Summary = reader.GetString(3),
            ActiveProcessName = reader.GetString(4),
            CapturedAtUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
        };
    }
}
