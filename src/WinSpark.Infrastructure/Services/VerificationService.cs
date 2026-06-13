using WinSpark.Domain.Entities;

using WinSpark.Domain.Interfaces.Automation;

using WinSpark.Domain.Interfaces.Connectors;

using WinSpark.Domain.Interfaces.Services;

using WinSpark.Domain.Models.Connectors;



namespace WinSpark.Infrastructure.Services;



public sealed class VerificationService : IVerificationService

{

    private readonly IApplicationConnectorRegistry _connectorRegistry;

    private readonly IReliabilityMetricsService _reliabilityMetrics;



    public VerificationService(

        IApplicationConnectorRegistry connectorRegistry,

        IReliabilityMetricsService reliabilityMetrics)

    {

        _connectorRegistry = connectorRegistry;

        _reliabilityMetrics = reliabilityMetrics;

    }



    public async Task<VerificationOutcome> VerifyExecutionAsync(

        AutomationExecutionEntity execution,

        AutomationExecutionSummary? summary,

        CancellationToken cancellationToken = default)

    {

        if (summary is null)

        {

            return new VerificationOutcome

            {

                Status = AutomationVerificationStatus.Unknown,

                Message = "No execution summary available for verification.",

                Level = 0,

                Confidence = 0

            };

        }



        if (!summary.Success)

        {

            await _reliabilityMetrics.RecordVerificationFailureAsync(execution.ExecutionId, execution.Error ?? "Execution failed", cancellationToken).ConfigureAwait(false);

            return new VerificationOutcome

            {

                Status = AutomationVerificationStatus.Failed,

                Message = execution.Error ?? "Rule execution did not succeed.",

                Level = 0,

                Confidence = 0

            };

        }



        foreach (var action in summary.ActionResults.Where(r => r.Success))

        {

            if (!action.Metadata.TryGetValue("connectorId", out var connectorId) ||

                string.IsNullOrWhiteSpace(connectorId))

                continue;



            var connector = _connectorRegistry.GetConnector(connectorId);

            if (connector is null)

                continue;



            var executeSend = action.Metadata.TryGetValue("executeSend", out var sendFlag) &&

                            string.Equals(sendFlag, "true", StringComparison.OrdinalIgnoreCase);

            var insertedOnly = action.Message.Contains("inserted", StringComparison.OrdinalIgnoreCase) ||

                               action.Message.Contains("approval", StringComparison.OrdinalIgnoreCase);



            var level = executeSend ? VerificationLevels.MessageSent

                : insertedOnly ? VerificationLevels.MessageInserted

                : VerificationLevels.MessageInserted;



            var actionId = action.Metadata.GetValueOrDefault("actionId", execution.ExecutionId);

            var result = await connector.VerifyActionAsync(actionId, cancellationToken).ConfigureAwait(false);



            if (result.Verified && result.Confidence >= 0.7)

            {

                var resolvedLevel = result.Level > 0 ? result.Level : level;

                return new VerificationOutcome

                {

                    Status = AutomationVerificationStatus.Verified,

                    Message = $"{VerificationLevels.GetLevelName(resolvedLevel)} — {result.Message}",

                    Level = resolvedLevel,

                    Confidence = result.Confidence

                };

            }



            await _reliabilityMetrics.RecordVerificationFailureAsync(execution.ExecutionId, result.Message, cancellationToken).ConfigureAwait(false);

            return new VerificationOutcome

            {

                Status = AutomationVerificationStatus.Failed,

                Message = result.Message,

                Level = level,

                Confidence = 0.35

            };

        }



        var hasConnectorActions = summary.ActionResults.Any(r => r.Metadata.ContainsKey("connectorId"));

        if (hasConnectorActions)

        {

            return new VerificationOutcome

            {

                Status = AutomationVerificationStatus.Unknown,

                Message = "Connector action completed but verification could not confirm outcome.",

                Level = VerificationLevels.MessageInserted,

                Confidence = 0.4

            };

        }



        return new VerificationOutcome

        {

            Status = AutomationVerificationStatus.Verified,

            Message = $"All {summary.ActionResults.Count} action(s) completed successfully.",

            Level = VerificationLevels.WorkflowCompleted,

            Confidence = 0.95

        };

    }

}


