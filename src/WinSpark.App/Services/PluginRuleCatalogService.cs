using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.App.Services;

public sealed class PluginRuleCatalogService
{
    private readonly IPluginRegistry _pluginRegistry;

    public PluginRuleCatalogService(IPluginRegistry pluginRegistry) => _pluginRegistry = pluginRegistry;

    public IReadOnlyList<SuggestedRuleItem> GetSuggestedRules(string? search = null)
    {
        var items = new List<SuggestedRuleItem>();

        foreach (var provider in _pluginRegistry.RuleProviders)
        {
            var category = provider.Name;
            foreach (var rule in provider.GetSuggestedRules())
            {
                items.Add(new SuggestedRuleItem
                {
                    PluginId = provider.Id,
                    PluginName = provider.Name,
                    Category = category,
                    Rule = rule
                });
            }
        }

        if (string.IsNullOrWhiteSpace(search))
            return items.OrderBy(i => i.Category).ThenBy(i => i.Rule.Name).ToList();

        return items.Where(i =>
                i.Rule.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.Rule.Description.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.PluginName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.Category.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Rule.Name)
            .ToList();
    }

    public async Task<IReadOnlyList<SuggestedRuleItem>> GetSuggestedRulesForProcessAsync(
        string processName,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<SuggestedRuleItem>();

        foreach (var provider in _pluginRegistry.RuleProviders)
        {
            var rules = await provider.GetRulesForProcessAsync(processName, cancellationToken).ConfigureAwait(false);
            foreach (var rule in rules)
            {
                items.Add(new SuggestedRuleItem
                {
                    PluginId = provider.Id,
                    PluginName = provider.Name,
                    Category = provider.Name,
                    Rule = rule
                });
            }
        }

        if (string.IsNullOrWhiteSpace(search))
            return items;

        return items.Where(i =>
                i.Rule.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                i.Rule.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}

public sealed class SuggestedRuleItem
{
    public string PluginId { get; init; } = string.Empty;
    public string PluginName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public AutomationRuleDefinition Rule { get; init; } = new();
    public string Name => Rule.Name;
    public string Description => Rule.Description;
    public string Label => $"{Rule.Name} ({PluginName})";
}
