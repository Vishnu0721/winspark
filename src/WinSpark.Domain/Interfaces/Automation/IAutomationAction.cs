using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationAction
{
    string TypeId { get; }
    string DisplayName { get; }
    string Category { get; }
    AutomationComponentDescriptor Descriptor { get; }
    Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default);
}
