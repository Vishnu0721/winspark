using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationCondition
{
    string TypeId { get; }
    string DisplayName { get; }
    string Category { get; }
    AutomationComponentDescriptor Descriptor { get; }
    Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default);
}
