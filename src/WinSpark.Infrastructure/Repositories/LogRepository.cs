using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Infrastructure.Repositories;

public sealed class LogRepository : ILogRepository, IRetentionCapableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public LogRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<long> InsertAsync(LogEntity log, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Logs (Level, Message, Source, Exception, TimestampUtc)
            VALUES ($level, $message, $source, $exception, $timestampUtc);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$level", log.Level);
        command.Parameters.AddWithValue("$message", log.Message);
        command.Parameters.AddWithValue("$source", log.Source);
        command.Parameters.AddWithValue("$exception", (object?)log.Exception ?? DBNull.Value);
        command.Parameters.AddWithValue("$timestampUtc", log.TimestampUtc.ToString("O"));

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<LogEntity>> GetRecentAsync(int count = 200, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Level, Message, Source, Exception, TimestampUtc
            FROM Logs ORDER BY TimestampUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$count", count);

        var results = new List<LogEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new LogEntity
            {
                Id = reader.GetInt64(0),
                Level = reader.GetString(1),
                Message = reader.GetString(2),
                Source = reader.GetString(3),
                Exception = reader.IsDBNull(4) ? null : reader.GetString(4),
                TimestampUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }

        return results;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await RetentionRepositoryExtensions.DeleteOlderThanAsync(connection, "Logs", "TimestampUtc", cutoffUtc, cancellationToken).ConfigureAwait(false);
    }
}
