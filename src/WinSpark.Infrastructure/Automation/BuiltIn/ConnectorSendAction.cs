using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation.BuiltIn;

public sealed class ConnectorSendAction : IAutomationAction
{
    private readonly IApplicationConnectorRegistry _connectorRegistry;

    public ConnectorSendAction(IApplicationConnectorRegistry connectorRegistry) => _connectorRegistry = connectorRegistry;

    public string TypeId => AutomationTypeIds.ActionConnectorSend;
    public string DisplayName => "Connector Send Message";
    public string Category => "Connectors";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "connectorId", DisplayName = "Connector ID", DataType = "string", IsRequired = true },
            new() { Name = "body", DisplayName = "Message Body", DataType = "string", IsRequired = true },
            new() { Name = "destination", DisplayName = "Destination", DataType = "string", IsRequired = false },
            new() { Name = "requiresApproval", DisplayName = "Requires Approval", DataType = "bool", IsRequired = false, DefaultValue = "true" },
            new() { Name = "executeSend", DisplayName = "Execute Send", DataType = "bool", IsRequired = false, DefaultValue = "false" }
        ]
    };

    public async Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("connectorId", out var connectorId) || string.IsNullOrWhiteSpace(connectorId))
            return AutomationActionResult.Failed("connectorId parameter is required.");

        if (!definition.Parameters.TryGetValue("body", out var body))
            return AutomationActionResult.Failed("body parameter is required.");

        var connector = _connectorRegistry.GetConnector(connectorId);
        if (connector is null)
            return AutomationActionResult.Failed($"Connector '{connectorId}' not found.");

        definition.Parameters.TryGetValue("destination", out var destination);
        var executeSend = definition.Parameters.TryGetValue("executeSend", out var sendFlag) &&
                          bool.TryParse(sendFlag, out var parsedSend) && parsedSend;
        var requiresApproval = !executeSend;

        if (definition.Parameters.TryGetValue("requiresApproval", out var approvalFlag) &&
            bool.TryParse(approvalFlag, out var explicitApproval) && explicitApproval)
        {
            requiresApproval = !executeSend;
        }

        var result = await connector.SendContentAsync(new ConnectorSendRequest
        {
            Destination = destination ?? string.Empty,
            Body = body,
            RequiresUserApproval = requiresApproval
        }, cancellationToken).ConfigureAwait(false);

        var actionId = Guid.NewGuid().ToString("N");
        var metadata = new Dictionary<string, string>
        {
            ["connectorId"] = connectorId,
            ["actionId"] = actionId,
            ["executeSend"] = (!requiresApproval).ToString()
        };

        if (!result.Success)
        {
            return new AutomationActionResult
            {
                Success = false,
                Result = Domain.Enums.AuditResultKind.Failure,
                ErrorMessage = result.Message,
                Message = result.Message,
                Metadata = metadata
            };
        }

        return new AutomationActionResult
        {
            Success = true,
            Result = Domain.Enums.AuditResultKind.Success,
            Message = result.Message,
            Metadata = metadata
        };
    }
}
