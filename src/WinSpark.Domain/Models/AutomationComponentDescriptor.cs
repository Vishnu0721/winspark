namespace WinSpark.Domain.Models;

public sealed class AutomationComponentDescriptor
{
    public string TypeId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string? Description { get; init; }
    public IReadOnlyList<AutomationParameterDescriptor> Parameters { get; init; } = [];
}

public sealed class AutomationParameterDescriptor
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DataType { get; init; } = "string";
    public bool IsRequired { get; init; }
    public string? DefaultValue { get; init; }
}
