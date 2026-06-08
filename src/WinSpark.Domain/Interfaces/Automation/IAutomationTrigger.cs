using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationTrigger
{
    string TypeId { get; }
    string DisplayName { get; }
    string Category { get; }
    AutomationComponentDescriptor Descriptor { get; }
    bool Matches(BusEvent busEvent, AutomationTriggerDefinition definition);
}
