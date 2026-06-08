using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class PluginRegistry : IPluginRegistry
{
    private readonly List<IPlugin> _plugins = [];
    private readonly List<IWindowAnalyzer> _analyzers = [];
    private readonly List<IAutomationProvider> _providers = [];
    private readonly List<IApplicationPlugin> _applicationPlugins = [];
    private readonly List<IEventProvider> _eventProviders = [];
    private readonly List<IActionProvider> _actionProviders = [];
    private readonly List<IRuleProvider> _ruleProviders = [];
    private readonly object _lock = new();

    public IReadOnlyList<IPlugin> Plugins
    {
        get { lock (_lock) return _plugins.ToList(); }
    }

    public IReadOnlyList<IWindowAnalyzer> WindowAnalyzers
    {
        get { lock (_lock) return _analyzers.ToList(); }
    }

    public IReadOnlyList<IAutomationProvider> AutomationProviders
    {
        get { lock (_lock) return _providers.ToList(); }
    }

    public IReadOnlyList<IApplicationPlugin> ApplicationPlugins
    {
        get { lock (_lock) return _applicationPlugins.ToList(); }
    }

    public IReadOnlyList<IEventProvider> EventProviders
    {
        get { lock (_lock) return _eventProviders.ToList(); }
    }

    public IReadOnlyList<IActionProvider> ActionProviders
    {
        get { lock (_lock) return _actionProviders.ToList(); }
    }

    public IReadOnlyList<IRuleProvider> RuleProviders
    {
        get { lock (_lock) return _ruleProviders.ToList(); }
    }

    public void RegisterPlugin(IPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        lock (_lock)
        {
            if (_plugins.Any(p => p.Id == plugin.Id))
                return;
            _plugins.Add(plugin);
        }
    }

    public void RegisterWindowAnalyzer(IWindowAnalyzer analyzer)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        lock (_lock)
        {
            if (_analyzers.Any(a => a.Id == analyzer.Id))
                return;
            _analyzers.Add(analyzer);
            RegisterPlugin(analyzer);
        }
    }

    public void RegisterAutomationProvider(IAutomationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_lock)
        {
            if (_providers.Any(p => p.Id == provider.Id))
                return;
            _providers.Add(provider);
            RegisterPlugin(provider);
        }
    }

    public void RegisterApplicationPlugin(IApplicationPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        lock (_lock)
        {
            if (_applicationPlugins.Any(p => p.Id == plugin.Id))
                return;
            _applicationPlugins.Add(plugin);
            RegisterPlugin(plugin);
        }
    }

    public void RegisterEventProvider(IEventProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_lock)
        {
            if (_eventProviders.Any(p => p.Id == provider.Id))
                return;
            _eventProviders.Add(provider);
            RegisterApplicationPlugin(provider);
        }
    }

    public void RegisterActionProvider(IActionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_lock)
        {
            if (_actionProviders.Any(p => p.Id == provider.Id))
                return;
            _actionProviders.Add(provider);
            RegisterApplicationPlugin(provider);
        }
    }

    public void RegisterRuleProvider(IRuleProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_lock)
        {
            if (_ruleProviders.Any(p => p.Id == provider.Id))
                return;
            _ruleProviders.Add(provider);
            RegisterApplicationPlugin(provider);
        }
    }

    public void RegisterPluginComponents(IApplicationPlugin plugin)
    {
        RegisterApplicationPlugin(plugin);

        if (plugin is IEventProvider eventProvider)
            RegisterEventProvider(eventProvider);

        if (plugin is IActionProvider actionProvider)
            RegisterActionProvider(actionProvider);

        if (plugin is IRuleProvider ruleProvider)
            RegisterRuleProvider(ruleProvider);

        if (plugin is IWindowAnalyzer analyzer)
            RegisterWindowAnalyzer(analyzer);

        if (plugin is IAutomationProvider automationProvider)
            RegisterAutomationProvider(automationProvider);
    }
}
