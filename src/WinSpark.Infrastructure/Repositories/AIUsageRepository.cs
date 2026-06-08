using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AIUsageRepository : IAIUsageRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AIUsageRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AIUsageEntity usage, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AIUsage (ProviderId, Model, Operation, PromptTokens, CompletionTokens, EstimatedCostUsd, Success, ErrorMessage, OccurredAtUtc)
            VALUES ($provider, $model, $op, $prompt, $completion, $cost, $success, $error, $at)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$provider", usage.ProviderId);
        command.Parameters.AddWithValue("$model", usage.Model);
        command.Parameters.AddWithValue("$op", usage.Operation);
        command.Parameters.AddWithValue("$prompt", usage.PromptTokens);
        command.Parameters.AddWithValue("$completion", usage.CompletionTokens);
        command.Parameters.AddWithValue("$cost", (double)usage.EstimatedCostUsd);
        command.Parameters.AddWithValue("$success", usage.Success ? 1 : 0);
        command.Parameters.AddWithValue("$error", (object?)usage.ErrorMessage ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", usage.OccurredAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<AIUsageSummary> GetSummaryAsync(DateTime? sinceUtc = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COALESCE(SUM(PromptTokens),0), COALESCE(SUM(CompletionTokens),0), COALESCE(SUM(EstimatedCostUsd),0)
            FROM AIUsage WHERE ($since IS NULL OR OccurredAtUtc >= $since);
            """;
        command.Parameters.AddWithValue("$since", sinceUtc?.ToString("O") ?? (object)DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var summary = new AIUsageSummary
        {
            TotalRequests = (int)reader.GetInt64(0),
            TotalPromptTokens = (int)reader.GetInt64(1),
            TotalCompletionTokens = (int)reader.GetInt64(2),
            TotalEstimatedCostUsd = (decimal)reader.GetDouble(3)
        };

        await using var byProvider = connection.CreateCommand();
        byProvider.CommandText = "SELECT ProviderId, COUNT(*) FROM AIUsage WHERE ($since IS NULL OR OccurredAtUtc >= $since) GROUP BY ProviderId;";
        byProvider.Parameters.AddWithValue("$since", sinceUtc?.ToString("O") ?? (object)DBNull.Value);
        var dict = new Dictionary<string, int>();
        await using var pr = await byProvider.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await pr.ReadAsync(cancellationToken).ConfigureAwait(false))
            dict[pr.GetString(0)] = (int)pr.GetInt64(1);

        return new AIUsageSummary
        {
            TotalRequests = summary.TotalRequests,
            TotalPromptTokens = summary.TotalPromptTokens,
            TotalCompletionTokens = summary.TotalCompletionTokens,
            TotalEstimatedCostUsd = summary.TotalEstimatedCostUsd,
            RequestsByProvider = dict
        };
    }

    public async Task<IReadOnlyList<AIUsageEntity>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProviderId, Model, Operation, PromptTokens, CompletionTokens, EstimatedCostUsd, Success, ErrorMessage, OccurredAtUtc
            FROM AIUsage ORDER BY OccurredAtUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        var list = new List<AIUsageEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AIUsageEntity
            {
                Id = reader.GetInt64(0),
                ProviderId = reader.GetString(1),
                Model = reader.GetString(2),
                Operation = reader.GetString(3),
                PromptTokens = (int)reader.GetInt64(4),
                CompletionTokens = (int)reader.GetInt64(5),
                EstimatedCostUsd = (decimal)reader.GetDouble(6),
                Success = reader.GetInt64(7) == 1,
                ErrorMessage = reader.IsDBNull(8) ? null : reader.GetString(8),
                OccurredAtUtc = DateTime.Parse(reader.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
