using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ApplicationRepository : IApplicationRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ApplicationRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<ApplicationEntity?> GetByProcessNameAsync(string processName, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, FriendlyName, ExecutablePath, FirstSeenUtc, LastSeenUtc
            FROM Applications WHERE ProcessName = $processName LIMIT 1;
            """;
        command.Parameters.AddWithValue("$processName", processName);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;

        return Map(reader);
    }

    public async Task<long> UpsertAsync(ApplicationEntity application, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Applications (ProcessName, FriendlyName, ExecutablePath, FirstSeenUtc, LastSeenUtc)
            VALUES ($processName, $friendlyName, $executablePath, $firstSeenUtc, $lastSeenUtc)
            ON CONFLICT(ProcessName) DO UPDATE SET
                FriendlyName = excluded.FriendlyName,
                ExecutablePath = CASE WHEN excluded.ExecutablePath != '' THEN excluded.ExecutablePath ELSE Applications.ExecutablePath END,
                LastSeenUtc = excluded.LastSeenUtc,
                FirstSeenUtc = Applications.FirstSeenUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$processName", application.ProcessName);
        command.Parameters.AddWithValue("$friendlyName", application.FriendlyName);
        command.Parameters.AddWithValue("$executablePath", application.ExecutablePath);
        command.Parameters.AddWithValue("$firstSeenUtc", application.FirstSeenUtc.ToString("O"));
        command.Parameters.AddWithValue("$lastSeenUtc", application.LastSeenUtc.ToString("O"));

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result);
    }

    public async Task<IReadOnlyList<ApplicationEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, FriendlyName, ExecutablePath, FirstSeenUtc, LastSeenUtc
            FROM Applications ORDER BY LastSeenUtc DESC;
            """;

        var results = new List<ApplicationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));

        return results;
    }

    private static ApplicationEntity Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ProcessName = reader.GetString(1),
        FriendlyName = reader.GetString(2),
        ExecutablePath = reader.GetString(3),
        FirstSeenUtc = DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind),
        LastSeenUtc = DateTime.Parse(reader.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
