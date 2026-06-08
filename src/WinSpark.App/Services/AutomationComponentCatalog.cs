using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Models;

namespace WinSpark.App.Services;

public sealed class AutomationComponentCatalog
{
    private readonly IAutomationComponentRegistry _registry;

    public AutomationComponentCatalog(IAutomationComponentRegistry registry) => _registry = registry;

    public IReadOnlyList<CatalogItem> GetTriggers(string? search = null) => Filter(_registry.GetTriggerDescriptors(), search);
    public IReadOnlyList<CatalogItem> GetConditions(string? search = null) => Filter(_registry.GetConditionDescriptors(), search);
    public IReadOnlyList<CatalogItem> GetActions(string? search = null) => Filter(_registry.GetActionDescriptors(), search);

    private static IReadOnlyList<CatalogItem> Filter(IReadOnlyList<AutomationComponentDescriptor> items, string? search)
    {
        var query = items.Select(d => new CatalogItem
        {
            TypeId = d.TypeId,
            DisplayName = d.DisplayName,
            Category = d.Category,
            Description = d.Description ?? string.Empty
        });

        if (string.IsNullOrWhiteSpace(search))
            return query.OrderBy(i => i.Category).ThenBy(i => i.DisplayName).ToList();

        return query.Where(i =>
                i.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.Category.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.TypeId.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.DisplayName)
            .ToList();
    }
}

public sealed class CatalogItem
{
    public string TypeId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Label => $"{DisplayName} ({Category})";
}
