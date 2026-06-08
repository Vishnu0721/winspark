using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Automation;

public interface IAutomationComponentRegistry
{
    IReadOnlyList<IAutomationTrigger> Triggers { get; }
    IReadOnlyList<IAutomationCondition> Conditions { get; }
    IReadOnlyList<IAutomationAction> Actions { get; }

    void RegisterTrigger(IAutomationTrigger trigger);
    void RegisterCondition(IAutomationCondition condition);
    void RegisterAction(IAutomationAction action);

    IAutomationTrigger? GetTrigger(string typeId);
    IAutomationCondition? GetCondition(string typeId);
    IAutomationAction? GetAction(string typeId);

    IReadOnlyList<AutomationComponentDescriptor> GetTriggerDescriptors();
    IReadOnlyList<AutomationComponentDescriptor> GetConditionDescriptors();
    IReadOnlyList<AutomationComponentDescriptor> GetActionDescriptors();
}
