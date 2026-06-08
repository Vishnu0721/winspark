using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation.BuiltIn;

internal abstract class ConditionBase(string typeId, string displayName) : IAutomationCondition
{
    public string TypeId => typeId;
    public string DisplayName => displayName;
    public string Category => "Filters";
    public abstract AutomationComponentDescriptor Descriptor { get; }
    public abstract Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default);
}

internal sealed class AlwaysTrueCondition : ConditionBase
{
    public AlwaysTrueCondition() : base(AutomationTypeIds.ConditionAlways, "Always (No Filter)") { }

    public override AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Description = "Always passes. Use when no additional filter is needed."
    };

    public override Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}

internal sealed class ProcessNameEqualsCondition : ConditionBase
{
    public ProcessNameEqualsCondition() : base(AutomationTypeIds.ConditionProcessNameEquals, "Process Name Equals") { }

    public override AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "processName", DisplayName = "Process Name", DataType = "string", IsRequired = true }
        ]
    };

    public override Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("processName", out var expected))
            return Task.FromResult(false);

        return Task.FromResult(string.Equals(context.ProcessName, expected, StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class ProcessNameContainsCondition : ConditionBase
{
    public ProcessNameContainsCondition() : base(AutomationTypeIds.ConditionProcessNameContains, "Process Name Contains") { }

    public override AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "text", DisplayName = "Contains Text", DataType = "string", IsRequired = true }
        ]
    };

    public override Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("text", out var text))
            return Task.FromResult(false);

        return Task.FromResult(context.ProcessName.Contains(text, StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class WindowTitleContainsCondition : ConditionBase
{
    public WindowTitleContainsCondition() : base(AutomationTypeIds.ConditionWindowTitleContains, "Window Title Contains") { }

    public override AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "text", DisplayName = "Contains Text", DataType = "string", IsRequired = true }
        ]
    };

    public override Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("text", out var text))
            return Task.FromResult(false);

        return Task.FromResult(context.WindowTitle.Contains(text, StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class WindowTitleEqualsCondition : ConditionBase
{
    public WindowTitleEqualsCondition() : base(AutomationTypeIds.ConditionWindowTitleEquals, "Window Title Equals") { }

    public override AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "title", DisplayName = "Window Title", DataType = "string", IsRequired = true }
        ]
    };

    public override Task<bool> EvaluateAsync(AutomationContext context, AutomationConditionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("title", out var title))
            return Task.FromResult(false);

        return Task.FromResult(string.Equals(context.WindowTitle, title, StringComparison.OrdinalIgnoreCase));
    }
}
