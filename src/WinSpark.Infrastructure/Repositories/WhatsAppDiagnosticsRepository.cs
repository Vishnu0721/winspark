using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class WhatsAppDiagnosticsRepository : IWhatsAppDiagnosticsRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public WhatsAppDiagnosticsRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task InsertAsync(WhatsAppDiagnosticEntity entity, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WhatsAppDiagnostics (DiagnosticId, RunId, TestName, WindowTitle, TreeSnapshotJson, FailurePoint, CapturedAtUtc)
            VALUES ($did, $run, $test, $title, $tree, $point, $captured);
            """;
        command.Parameters.AddWithValue("$did", entity.DiagnosticId);
        command.Parameters.AddWithValue("$run", entity.RunId);
        command.Parameters.AddWithValue("$test", entity.TestName);
        command.Parameters.AddWithValue("$title", entity.WindowTitle);
        command.Parameters.AddWithValue("$tree", entity.TreeSnapshotJson);
        command.Parameters.AddWithValue("$point", entity.FailurePoint);
        command.Parameters.AddWithValue("$captured", entity.CapturedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WhatsAppDiagnosticEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, DiagnosticId, RunId, TestName, WindowTitle, TreeSnapshotJson, FailurePoint, CapturedAtUtc
            FROM WhatsAppDiagnostics ORDER BY CapturedAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var list = new List<WhatsAppDiagnosticEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WhatsAppDiagnosticEntity
            {
                Id = reader.GetInt64(0),
                DiagnosticId = reader.GetString(1),
                RunId = reader.GetString(2),
                TestName = reader.GetString(3),
                WindowTitle = reader.GetString(4),
                TreeSnapshotJson = reader.GetString(5),
                FailurePoint = reader.GetString(6),
                CapturedAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
