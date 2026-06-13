using Microsoft.Data.Sqlite;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class SqliteStrategyMetricStore
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteStrategyMetricStore(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task RecordAsync(string strategy, bool success, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO WhatsAppStrategyMetrics (StrategyName, SuccessCount, FailureCount, LastUsedUtc)
            VALUES ($name, $success, $fail, $used)
            ON CONFLICT(StrategyName) DO UPDATE SET
                SuccessCount = SuccessCount + $success,
                FailureCount = FailureCount + $fail,
                LastUsedUtc = $used;
            """;
        command.Parameters.AddWithValue("$name", strategy);
        command.Parameters.AddWithValue("$success", success ? 1 : 0);
        command.Parameters.AddWithValue("$fail", success ? 0 : 1);
        command.Parameters.AddWithValue("$used", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<(string Name, int Success, int Fail)>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT StrategyName, SuccessCount, FailureCount FROM WhatsAppStrategyMetrics ORDER BY StrategyName;";
        var list = new List<(string, int, int)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add((reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
        return list;
    }
}
