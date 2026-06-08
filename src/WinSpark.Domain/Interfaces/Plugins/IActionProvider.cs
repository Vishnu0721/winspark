using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Plugins;

public interface IActionProvider : IApplicationPlugin
{
    IReadOnlyList<IAutomationAction> Actions { get; }
    Task<AutomationActionResult> ExecuteActionAsync(string actionTypeId, AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default);
}
