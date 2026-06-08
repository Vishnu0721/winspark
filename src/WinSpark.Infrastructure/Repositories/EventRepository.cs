using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Infrastructure.Repositories;

public sealed class EventRepository : IEventRepository, IRetentionCapableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public EventRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<long> InsertAsync(EventEntity eventEntity, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Events (EventType, ProcessName, ProcessId, WindowHandle, WindowTitle, Details, OccurredAtUtc)
            VALUES ($eventType, $processName, $processId, $windowHandle, $windowTitle, $details, $occurredAtUtc);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$eventType", (int)eventEntity.EventType);
        command.Parameters.AddWithValue("$processName", eventEntity.ProcessName);
        command.Parameters.AddWithValue("$processId", eventEntity.ProcessId);
        command.Parameters.AddWithValue("$windowHandle", eventEntity.WindowHandle);
        command.Parameters.AddWithValue("$windowTitle", eventEntity.WindowTitle);
        command.Parameters.AddWithValue("$details", eventEntity.Details);
        command.Parameters.AddWithValue("$occurredAtUtc", eventEntity.OccurredAtUtc.ToString("O"));

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<EventEntity>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, EventType, ProcessName, ProcessId, WindowHandle, WindowTitle, Details, OccurredAtUtc
            FROM Events ORDER BY OccurredAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$count", count);

        var results = new List<EventEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new EventEntity
            {
                Id = reader.GetInt64(0),
                EventType = (EventTypeKind)reader.GetInt32(1),
                ProcessName = reader.GetString(2),
                ProcessId = reader.GetInt32(3),
                WindowHandle = reader.GetInt64(4),
                WindowTitle = reader.GetString(5),
                Details = reader.GetString(6),
                OccurredAtUtc = DateTime.Parse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }

        return results;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await RetentionRepositoryExtensions.DeleteOlderThanAsync(connection, "Events", "OccurredAtUtc", cutoffUtc, cancellationToken).ConfigureAwait(false);
    }
}
