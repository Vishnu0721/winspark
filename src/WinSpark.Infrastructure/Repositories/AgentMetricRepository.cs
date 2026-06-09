using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AgentMetricRepository : IAgentMetricRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public AgentMetricRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task InsertAsync(AgentMetricEntity metric, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO AgentMetrics (AgentId, MetricName, MetricValue, RecordedAtUtc) VALUES ($agent, $name, $val, $at);";
        command.Parameters.AddWithValue("$agent", metric.AgentId);
        command.Parameters.AddWithValue("$name", metric.MetricName);
        command.Parameters.AddWithValue("$val", metric.MetricValue);
        command.Parameters.AddWithValue("$at", metric.RecordedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentMetricEntity>> GetByAgentAsync(string agentId, int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, AgentId, MetricName, MetricValue, RecordedAtUtc FROM AgentMetrics WHERE AgentId=$agent ORDER BY RecordedAtUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<AgentMetricEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AgentMetricEntity
            {
                Id = reader.GetInt64(0), AgentId = reader.GetString(1), MetricName = reader.GetString(2),
                MetricValue = reader.GetDouble(3),
                RecordedAtUtc = DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task<IReadOnlyDictionary<string, double>> GetAggregatesAsync(string agentId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MetricName, AVG(MetricValue) FROM AgentMetrics WHERE AgentId=$agent GROUP BY MetricName;";
        command.Parameters.AddWithValue("$agent", agentId);
        var dict = new Dictionary<string, double>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            dict[reader.GetString(0)] = reader.GetDouble(1);
        return dict;
    }
}
