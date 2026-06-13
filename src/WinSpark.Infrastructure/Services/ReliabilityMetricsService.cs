using Microsoft.Data.Sqlite;

using WinSpark.Domain.Entities;

using WinSpark.Domain.Interfaces.Repositories;

using WinSpark.Domain.Interfaces.Services;

using WinSpark.Domain.Models.Connectors;

using WinSpark.Infrastructure.Data;



namespace WinSpark.Infrastructure.Services;



public sealed class ReliabilityMetricsService : IReliabilityMetricsService

{

    private readonly IAutomationExecutionRepository _executionRepository;

    private readonly IConnectorValidationRepository _validationRepository;

    private readonly SqliteConnectionFactory _connectionFactory;



    public ReliabilityMetricsService(

        IAutomationExecutionRepository executionRepository,

        IConnectorValidationRepository validationRepository,

        SqliteConnectionFactory connectionFactory)

    {

        _executionRepository = executionRepository;

        _validationRepository = validationRepository;

        _connectionFactory = connectionFactory;

    }



    public async Task<ReliabilityHealthReport> GetHealthReportAsync(CancellationToken cancellationToken = default)

    {

        var executions = await _executionRepository.GetRecentAsync(100, cancellationToken).ConfigureAwait(false);

        var validations = await _validationRepository.GetRecentAsync(limit: 200, cancellationToken: cancellationToken).ConfigureAwait(false);



        var executionScore = executions.Count == 0

            ? 0.0

            : executions.Count(e => e.Status == AutomationExecutionStatus.Completed) / (double)executions.Count;



        var verificationScore = executions.Count == 0

            ? 0.0

            : executions.Count(e => e.VerificationStatus == AutomationVerificationStatus.Verified) / (double)executions.Count;



        var scored = validations.Where(v => v.StepStatus is not ("Skipped" or "PrerequisiteMissing")).ToList();

        var validationProvenScore = scored.Count == 0

            ? 0.0

            : scored.Count(v => v.ProvenSuccess) / (double)scored.Count;



        var capabilityAvg = await GetAverageProvenCapabilityRateAsync(cancellationToken).ConfigureAwait(false);

        var monitoringScore = capabilityAvg;



        var overall = (monitoringScore * 0.25) + (executionScore * 0.35) + (verificationScore * 0.40);



        return new ReliabilityHealthReport

        {

            MonitoringScore = monitoringScore,

            ExecutionScore = executionScore,

            VerificationScore = verificationScore,

            OverallReliability = overall,

            Summary = $"Proven capabilities: {capabilityAvg:P0} | Harness proven: {validationProvenScore:P0} | Execution: {executionScore:P0}"

        };

    }



    private async Task<double> GetAverageProvenCapabilityRateAsync(CancellationToken cancellationToken)

    {

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            SELECT Operation, ProvenSuccess FROM WhatsAppConnectorAnalytics

            ORDER BY RecordedAtUtc DESC LIMIT 200;

            """;

        var byOp = new Dictionary<string, List<bool>>(StringComparer.OrdinalIgnoreCase);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))

        {

            var op = reader.GetString(0);

            if (!byOp.TryGetValue(op, out var list))

            {

                list = [];

                byOp[op] = list;

            }

            list.Add(reader.GetInt64(1) == 1);

        }



        if (byOp.Count == 0)

            return 0;



        var rates = byOp.Values

            .Where(v => v.Count > 0)

            .Select(v => v.Count(r => r) / (double)v.Count)

            .ToList();

        return rates.Count == 0 ? 0 : rates.Average();

    }



    public async Task RecordConnectorFailureAsync(string connectorId, string reason, CancellationToken cancellationToken = default)

    {

        await InsertMetricAsync("connector.failure", connectorId, reason, cancellationToken).ConfigureAwait(false);

    }



    public async Task RecordVerificationFailureAsync(string executionId, string reason, CancellationToken cancellationToken = default)

    {

        await InsertMetricAsync("verification.failure", executionId, reason, cancellationToken).ConfigureAwait(false);

    }



    private async Task InsertMetricAsync(string kind, string referenceId, string summary, CancellationToken cancellationToken)

    {

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            INSERT INTO ReliabilityMetricEvents (EventId, MetricKind, ReferenceId, Summary, RecordedAtUtc)

            VALUES ($eid, $kind, $ref, $summary, $recorded);

            """;

        command.Parameters.AddWithValue("$eid", Guid.NewGuid().ToString("N"));

        command.Parameters.AddWithValue("$kind", kind);

        command.Parameters.AddWithValue("$ref", referenceId);

        command.Parameters.AddWithValue("$summary", summary);

        command.Parameters.AddWithValue("$recorded", DateTime.UtcNow.ToString("O"));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

    }

}


