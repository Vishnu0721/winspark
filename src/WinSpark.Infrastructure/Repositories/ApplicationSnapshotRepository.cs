using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ApplicationSnapshotRepository : IApplicationSnapshotRepository, IRetentionCapableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ApplicationSnapshotRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<long> InsertAsync(ApplicationSnapshotEntity snapshot, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ApplicationSnapshots
            (ApplicationId, WindowHandle, WindowTitle, ProcessName, ProcessId, MemoryBytes, CpuPercent, WindowState, IsActive, CapturedAtUtc)
            VALUES ($applicationId, $windowHandle, $windowTitle, $processName, $processId, $memoryBytes, $cpuPercent, $windowState, $isActive, $capturedAtUtc);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$applicationId", snapshot.ApplicationId.HasValue ? snapshot.ApplicationId.Value : DBNull.Value);
        command.Parameters.AddWithValue("$windowHandle", snapshot.WindowHandle);
        command.Parameters.AddWithValue("$windowTitle", snapshot.WindowTitle);
        command.Parameters.AddWithValue("$processName", snapshot.ProcessName);
        command.Parameters.AddWithValue("$processId", snapshot.ProcessId);
        command.Parameters.AddWithValue("$memoryBytes", snapshot.MemoryBytes);
        command.Parameters.AddWithValue("$cpuPercent", snapshot.CpuPercent);
        command.Parameters.AddWithValue("$windowState", (int)snapshot.WindowState);
        command.Parameters.AddWithValue("$isActive", snapshot.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$capturedAtUtc", snapshot.CapturedAtUtc.ToString("O"));

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<ApplicationSnapshotEntity>> GetRecentAsync(int count = 50, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ApplicationId, WindowHandle, WindowTitle, ProcessName, ProcessId,
                   MemoryBytes, CpuPercent, WindowState, IsActive, CapturedAtUtc
            FROM ApplicationSnapshots ORDER BY CapturedAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$count", count);

        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ApplicationSnapshotEntity>> GetByWindowHandleAsync(long windowHandle, int count = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ApplicationId, WindowHandle, WindowTitle, ProcessName, ProcessId,
                   MemoryBytes, CpuPercent, WindowState, IsActive, CapturedAtUtc
            FROM ApplicationSnapshots WHERE WindowHandle = $windowHandle
            ORDER BY CapturedAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$windowHandle", windowHandle);
        command.Parameters.AddWithValue("$count", count);

        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ApplicationSnapshotEntity>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var results = new List<ApplicationSnapshotEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static ApplicationSnapshotEntity Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ApplicationId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
        WindowHandle = reader.GetInt64(2),
        WindowTitle = reader.GetString(3),
        ProcessName = reader.GetString(4),
        ProcessId = reader.GetInt32(5),
        MemoryBytes = reader.GetInt64(6),
        CpuPercent = reader.GetDouble(7),
        WindowState = (WindowStateKind)reader.GetInt32(8),
        IsActive = reader.GetInt32(9) == 1,
        CapturedAtUtc = DateTime.Parse(reader.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };

    public async Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await RetentionRepositoryExtensions.DeleteOlderThanAsync(connection, "ApplicationSnapshots", "CapturedAtUtc", cutoffUtc, cancellationToken).ConfigureAwait(false);
    }
}
