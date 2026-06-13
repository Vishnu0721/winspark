using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ApplicationStateRepository : IApplicationStateRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ApplicationStateRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(ApplicationStateEntity state, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ApplicationStates (StateId, AppName, Platform, Version, StateJson, CapturedAtUtc)
            VALUES ($sid, $app, $platform, $ver, $json, $captured)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$sid", state.StateId);
        command.Parameters.AddWithValue("$app", state.AppName);
        command.Parameters.AddWithValue("$platform", state.Platform);
        command.Parameters.AddWithValue("$ver", state.Version);
        command.Parameters.AddWithValue("$json", state.StateJson);
        command.Parameters.AddWithValue("$captured", state.CapturedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<ApplicationStateEntity?> GetLatestAsync(string appName, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, StateId, AppName, Platform, Version, StateJson, CapturedAtUtc
            FROM ApplicationStates WHERE AppName=$app ORDER BY CapturedAtUtc DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$app", appName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadEntity(reader) : null;
    }

    public async Task<IReadOnlyList<ApplicationStateEntity>> GetHistoryAsync(string appName, int limit = 20, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, StateId, AppName, Platform, Version, StateJson, CapturedAtUtc
            FROM ApplicationStates WHERE AppName=$app ORDER BY CapturedAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$app", appName);
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<ApplicationStateEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(ReadEntity(reader));
        return list;
    }

    public async Task<int> GetNextVersionAsync(string appName, CancellationToken cancellationToken = default)
    {
        var latest = await GetLatestAsync(appName, cancellationToken).ConfigureAwait(false);
        return (latest?.Version ?? 0) + 1;
    }

    private static ApplicationStateEntity ReadEntity(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        StateId = reader.GetString(1),
        AppName = reader.GetString(2),
        Platform = reader.GetString(3),
        Version = reader.GetInt32(4),
        StateJson = reader.GetString(5),
        CapturedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
