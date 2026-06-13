using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AiExecutionTraceRepository : IAiExecutionTraceRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AiExecutionTraceRepository(SqliteConnectionFactory connectionFactory) =>
        _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AiExecutionTraceEntity trace, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO AiExecutionTraces (
                TraceId, OperationType, ChatName, TimestampUtc, ProviderRequested, ProviderUsed,
                ModelRequested, ModelUsed, RequestSucceeded, FailureReason, RetryCount,
                RequestTokens, ResponseTokens, DurationMs, SystemPrompt, UserPrompt,
                ConversationHistory, MemorySnapshot, Topic, CommitmentsJson, QuestionsJson,
                ActionItemsJson, PromptSizeChars, PromptSizeTokens, RawResponse, ProcessedResponse,
                ReplySource, SelectionReason, ContextValidationJson)
            VALUES (
                $traceId, $op, $chat, $ts, $provReq, $provUsed, $modelReq, $modelUsed, $ok, $fail,
                $retry, $reqTok, $resTok, $dur, $sys, $user, $hist, $mem, $topic, $commit, $quest,
                $actions, $chars, $tok, $raw, $proc, $source, $reason, $ctx)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$traceId", trace.TraceId);
        command.Parameters.AddWithValue("$op", trace.OperationType);
        command.Parameters.AddWithValue("$chat", (object?)trace.ChatName ?? DBNull.Value);
        command.Parameters.AddWithValue("$ts", trace.TimestampUtc.ToString("O"));
        command.Parameters.AddWithValue("$provReq", trace.ProviderRequested);
        command.Parameters.AddWithValue("$provUsed", trace.ProviderUsed);
        command.Parameters.AddWithValue("$modelReq", trace.ModelRequested);
        command.Parameters.AddWithValue("$modelUsed", trace.ModelUsed);
        command.Parameters.AddWithValue("$ok", trace.RequestSucceeded ? 1 : 0);
        command.Parameters.AddWithValue("$fail", (object?)trace.FailureReason ?? DBNull.Value);
        command.Parameters.AddWithValue("$retry", trace.RetryCount);
        command.Parameters.AddWithValue("$reqTok", trace.RequestTokens);
        command.Parameters.AddWithValue("$resTok", trace.ResponseTokens);
        command.Parameters.AddWithValue("$dur", trace.DurationMs);
        command.Parameters.AddWithValue("$sys", (object?)trace.SystemPrompt ?? DBNull.Value);
        command.Parameters.AddWithValue("$user", (object?)trace.UserPrompt ?? DBNull.Value);
        command.Parameters.AddWithValue("$hist", (object?)trace.ConversationHistory ?? DBNull.Value);
        command.Parameters.AddWithValue("$mem", (object?)trace.MemorySnapshot ?? DBNull.Value);
        command.Parameters.AddWithValue("$topic", (object?)trace.Topic ?? DBNull.Value);
        command.Parameters.AddWithValue("$commit", (object?)trace.CommitmentsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$quest", (object?)trace.QuestionsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$actions", (object?)trace.ActionItemsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$chars", trace.PromptSizeChars);
        command.Parameters.AddWithValue("$tok", trace.PromptSizeTokens);
        command.Parameters.AddWithValue("$raw", (object?)trace.RawResponse ?? DBNull.Value);
        command.Parameters.AddWithValue("$proc", (object?)trace.ProcessedResponse ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", trace.ReplySource);
        command.Parameters.AddWithValue("$reason", (object?)trace.SelectionReason ?? DBNull.Value);
        command.Parameters.AddWithValue("$ctx", (object?)trace.ContextValidationJson ?? DBNull.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<AiExecutionTraceEntity?> GetByTraceIdAsync(string traceId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM AiExecutionTraces WHERE TraceId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", traceId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadEntity(reader) : null;
    }

    public async Task<AiDiagnosticsAnalyticsSummary> GetAnalyticsSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                COUNT(*),
                SUM(CASE WHEN ReplySource = 'GPT55' THEN 1 ELSE 0 END),
                SUM(CASE WHEN ReplySource IN ('Heuristic','Template','Fallback') THEN 1 ELSE 0 END),
                AVG(RequestTokens), AVG(ResponseTokens), AVG(DurationMs)
            FROM AiExecutionTraces;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return new AiDiagnosticsAnalyticsSummary();

        var total = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
        var gpt = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
        var fallback = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
        var avgPrompt = reader.IsDBNull(3) ? 0 : reader.GetDouble(3);
        var avgResponse = reader.IsDBNull(4) ? 0 : reader.GetDouble(4);
        var avgLatency = reader.IsDBNull(5) ? 0 : reader.GetDouble(5);

        var topFail = await GetTopFailureReasonAsync(connection, cancellationToken).ConfigureAwait(false);
        var denom = Math.Max(total, 1);

        return new AiDiagnosticsAnalyticsSummary
        {
            TotalCalls = total,
            GptUsagePercent = total == 0 ? 0 : (double)gpt / total * 100,
            FallbackUsagePercent = total == 0 ? 0 : (double)fallback / total * 100,
            AveragePromptTokens = avgPrompt,
            AverageResponseTokens = avgResponse,
            AverageLatencyMs = avgLatency,
            TopFailureReason = topFail,
            Summary = $"Calls {total} | GPT {gpt * 100.0 / denom:F0}% | Fallback {fallback * 100.0 / denom:F0}% | Avg latency {avgLatency:F0}ms"
        };
    }

    private static async Task<string> GetTopFailureReasonAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT FailureReason, COUNT(*) c FROM AiExecutionTraces
            WHERE FailureReason IS NOT NULL AND FailureReason != ''
            GROUP BY FailureReason ORDER BY c DESC LIMIT 1;
            """;
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result?.ToString() ?? string.Empty;
    }

    private static AiExecutionTraceEntity ReadEntity(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(reader.GetOrdinal("Id")),
        TraceId = reader.GetString(reader.GetOrdinal("TraceId")),
        OperationType = reader.GetString(reader.GetOrdinal("OperationType")),
        ChatName = reader.IsDBNull(reader.GetOrdinal("ChatName")) ? null : reader.GetString(reader.GetOrdinal("ChatName")),
        TimestampUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("TimestampUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
        ProviderRequested = reader.GetString(reader.GetOrdinal("ProviderRequested")),
        ProviderUsed = reader.GetString(reader.GetOrdinal("ProviderUsed")),
        ModelRequested = reader.GetString(reader.GetOrdinal("ModelRequested")),
        ModelUsed = reader.GetString(reader.GetOrdinal("ModelUsed")),
        RequestSucceeded = reader.GetInt32(reader.GetOrdinal("RequestSucceeded")) == 1,
        FailureReason = reader.IsDBNull(reader.GetOrdinal("FailureReason")) ? null : reader.GetString(reader.GetOrdinal("FailureReason")),
        RetryCount = reader.GetInt32(reader.GetOrdinal("RetryCount")),
        RequestTokens = reader.GetInt32(reader.GetOrdinal("RequestTokens")),
        ResponseTokens = reader.GetInt32(reader.GetOrdinal("ResponseTokens")),
        DurationMs = reader.GetDouble(reader.GetOrdinal("DurationMs")),
        SystemPrompt = reader.IsDBNull(reader.GetOrdinal("SystemPrompt")) ? null : reader.GetString(reader.GetOrdinal("SystemPrompt")),
        UserPrompt = reader.IsDBNull(reader.GetOrdinal("UserPrompt")) ? null : reader.GetString(reader.GetOrdinal("UserPrompt")),
        ConversationHistory = reader.IsDBNull(reader.GetOrdinal("ConversationHistory")) ? null : reader.GetString(reader.GetOrdinal("ConversationHistory")),
        MemorySnapshot = reader.IsDBNull(reader.GetOrdinal("MemorySnapshot")) ? null : reader.GetString(reader.GetOrdinal("MemorySnapshot")),
        Topic = reader.IsDBNull(reader.GetOrdinal("Topic")) ? null : reader.GetString(reader.GetOrdinal("Topic")),
        CommitmentsJson = reader.IsDBNull(reader.GetOrdinal("CommitmentsJson")) ? null : reader.GetString(reader.GetOrdinal("CommitmentsJson")),
        QuestionsJson = reader.IsDBNull(reader.GetOrdinal("QuestionsJson")) ? null : reader.GetString(reader.GetOrdinal("QuestionsJson")),
        ActionItemsJson = reader.IsDBNull(reader.GetOrdinal("ActionItemsJson")) ? null : reader.GetString(reader.GetOrdinal("ActionItemsJson")),
        PromptSizeChars = reader.GetInt32(reader.GetOrdinal("PromptSizeChars")),
        PromptSizeTokens = reader.GetInt32(reader.GetOrdinal("PromptSizeTokens")),
        RawResponse = reader.IsDBNull(reader.GetOrdinal("RawResponse")) ? null : reader.GetString(reader.GetOrdinal("RawResponse")),
        ProcessedResponse = reader.IsDBNull(reader.GetOrdinal("ProcessedResponse")) ? null : reader.GetString(reader.GetOrdinal("ProcessedResponse")),
        ReplySource = reader.GetString(reader.GetOrdinal("ReplySource")),
        SelectionReason = reader.IsDBNull(reader.GetOrdinal("SelectionReason")) ? null : reader.GetString(reader.GetOrdinal("SelectionReason")),
        ContextValidationJson = reader.IsDBNull(reader.GetOrdinal("ContextValidationJson")) ? null : reader.GetString(reader.GetOrdinal("ContextValidationJson"))
    };
}
