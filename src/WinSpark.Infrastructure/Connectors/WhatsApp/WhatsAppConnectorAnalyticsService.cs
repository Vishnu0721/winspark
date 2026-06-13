using Microsoft.Data.Sqlite;

using WinSpark.Domain.Constants;

using WinSpark.Domain.Interfaces.Connectors;

using WinSpark.Domain.Interfaces.Repositories;

using WinSpark.Domain.Models.Connectors;

using WinSpark.Infrastructure.Data;



namespace WinSpark.Infrastructure.Connectors.WhatsApp;



public sealed class WhatsAppConnectorAnalyticsService : IWhatsAppConnectorAnalytics

{

    private readonly SqliteConnectionFactory _connectionFactory;

    private readonly IConnectorValidationRepository _validationRepository;

    private readonly SqliteStrategyMetricStore _strategyMetrics;



    public WhatsAppConnectorAnalyticsService(

        SqliteConnectionFactory connectionFactory,

        IConnectorValidationRepository validationRepository,

        SqliteStrategyMetricStore strategyMetrics)

    {

        _connectionFactory = connectionFactory;

        _validationRepository = validationRepository;

        _strategyMetrics = strategyMetrics;

    }



    public Task RecordOperationAsync(string operation, bool success, string? strategy = null, CancellationToken cancellationToken = default) =>

        RecordOperationWithEvidenceAsync(new CapabilityEvidence

        {

            Capability = MapOperationToCapability(operation),

            ClaimedSuccess = success,

            ProvenSuccess = false,

            EvidenceSummary = success ? "Legacy record — no evidence captured" : "Operation failed"

        }, strategy, cancellationToken);



    public async Task RecordOperationWithEvidenceAsync(CapabilityEvidence evidence, string? strategy = null, CancellationToken cancellationToken = default)

    {

        var operation = MapCapabilityToOperation(evidence.Capability);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            INSERT INTO WhatsAppConnectorAnalytics (Operation, Success, StrategyUsed, EvidenceJson, ProvenSuccess, ClaimedSuccess, RecordedAtUtc)

            VALUES ($op, $success, $strategy, $evidence, $proven, $claimed, $recorded);

            """;

        command.Parameters.AddWithValue("$op", operation);

        command.Parameters.AddWithValue("$success", evidence.ProvenSuccess ? 1 : 0);

        command.Parameters.AddWithValue("$strategy", (object?)strategy ?? DBNull.Value);

        command.Parameters.AddWithValue("$evidence", CapabilityEvidenceEvaluator.ToJson(evidence));

        command.Parameters.AddWithValue("$proven", evidence.ProvenSuccess ? 1 : 0);

        command.Parameters.AddWithValue("$claimed", evidence.ClaimedSuccess ? 1 : 0);

        command.Parameters.AddWithValue("$recorded", DateTime.UtcNow.ToString("O"));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

    }



    public async Task<WhatsAppConnectorAnalyticsReport> GetReportAsync(CancellationToken cancellationToken = default)

    {

        var detect = await GetProvenRateAsync(ConnectorCapabilities.Detect, cancellationToken).ConfigureAwait(false);

        var read = await GetProvenRateAsync(ConnectorCapabilities.Read, cancellationToken).ConfigureAwait(false);

        var input = await GetProvenRateAsync(ConnectorCapabilities.Input, cancellationToken).ConfigureAwait(false);

        var write = await GetProvenRateAsync(ConnectorCapabilities.Write, cancellationToken).ConfigureAwait(false);

        var send = await GetProvenRateAsync(ConnectorCapabilities.Send, cancellationToken).ConfigureAwait(false);

        var verify = await GetProvenRateAsync(ConnectorCapabilities.Verify, cancellationToken).ConfigureAwait(false);



        var harness = await _validationRepository.GetRecentAsync(WinSparkConstants.WhatsAppConnectorId, 80, cancellationToken).ConfigureAwait(false);

        var scored = harness.Where(h => h.StepStatus is not ("Skipped" or "PrerequisiteMissing")).ToList();

        var harnessProvenRate = scored.Count == 0 ? 0 : scored.Count(h => h.ProvenSuccess) * 100.0 / scored.Count;



        var strategies = await _strategyMetrics.GetAllAsync(cancellationToken).ConfigureAwait(false);

        var strategyMetrics = strategies.Select(s => new StrategyMetric

        {

            StrategyName = s.Name,

            SuccessCount = s.Success,

            FailureCount = s.Fail

        }).ToList();



        return new WhatsAppConnectorAnalyticsReport

        {

            ReadSuccessRate = read,

            WriteSuccessRate = write,

            VerifySuccessRate = verify,

            UnreadDetectionAccuracy = detect,

            InputDetectionAccuracy = input,

            OverallHarnessRate = harnessProvenRate,

            StrategyMetrics = strategyMetrics,

            Summary = $"Proven — Detect {detect:F0}% Read {read:F0}% Input {input:F0}% Write {write:F0}% Send {send:F0}% Verify {verify:F0}%"

        };

    }



    private async Task<double> GetProvenRateAsync(string capability, CancellationToken cancellationToken)

    {

        var operation = MapCapabilityToOperation(capability);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            SELECT ProvenSuccess FROM WhatsAppConnectorAnalytics

            WHERE Operation = $op ORDER BY RecordedAtUtc DESC LIMIT 100;

            """;

        command.Parameters.AddWithValue("$op", operation);

        var results = new List<bool>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))

            results.Add(reader.GetInt64(0) == 1);

        return results.Count == 0 ? 0 : results.Count(r => r) * 100.0 / results.Count;

    }



    private static string MapCapabilityToOperation(string capability) => capability switch

    {

        ConnectorCapabilities.Detect => "detect",

        ConnectorCapabilities.Read => "read",

        ConnectorCapabilities.Input => "input",

        ConnectorCapabilities.Write => "write",

        ConnectorCapabilities.Send => "send",

        ConnectorCapabilities.Verify => "verify",

        _ => capability

    };



    private static string MapOperationToCapability(string operation) => operation switch

    {

        "detect" => ConnectorCapabilities.Detect,

        "read" => ConnectorCapabilities.Read,

        "input" => ConnectorCapabilities.Input,

        "write" => ConnectorCapabilities.Write,

        "send" => ConnectorCapabilities.Send,

        "verify" => ConnectorCapabilities.Verify,

        _ => operation

    };

}


