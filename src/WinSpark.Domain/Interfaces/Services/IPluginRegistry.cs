using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Plugins;

namespace WinSpark.Domain.Interfaces.Services;

public interface IPluginRegistry
{
    IReadOnlyList<IPlugin> Plugins { get; }
    IReadOnlyList<IWindowAnalyzer> WindowAnalyzers { get; }
    IReadOnlyList<IAutomationProvider> AutomationProviders { get; }
    IReadOnlyList<IApplicationPlugin> ApplicationPlugins { get; }
    IReadOnlyList<IEventProvider> EventProviders { get; }
    IReadOnlyList<IActionProvider> ActionProviders { get; }
    IReadOnlyList<IRuleProvider> RuleProviders { get; }

    void RegisterPlugin(IPlugin plugin);
    void RegisterWindowAnalyzer(IWindowAnalyzer analyzer);
    void RegisterAutomationProvider(IAutomationProvider provider);
    void RegisterApplicationPlugin(IApplicationPlugin plugin);
    void RegisterEventProvider(IEventProvider provider);
    void RegisterActionProvider(IActionProvider provider);
    void RegisterRuleProvider(IRuleProvider provider);

    void RegisterPluginComponents(IApplicationPlugin plugin);
}