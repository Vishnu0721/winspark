using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class PluginManager : IPluginManager
{
    private readonly IPluginRegistry _registry;
    private readonly IAutomationComponentRegistry _componentRegistry;
    private readonly PluginAssemblyLoader _assemblyLoader;
    private readonly PluginManifestLoader _manifestLoader;
    private readonly ILogger<PluginManager> _logger;
    private readonly ConcurrentDictionary<string, PluginHealthInfo> _health = new(StringComparer.OrdinalIgnoreCase);

    public PluginManager(
        IPluginRegistry registry,
        IAutomationComponentRegistry componentRegistry,
        PluginAssemblyLoader assemblyLoader,
        PluginManifestLoader manifestLoader,
        ILogger<PluginManager> logger)
    {
        _registry = registry;
        _componentRegistry = componentRegistry;
        _assemblyLoader = assemblyLoader;
        _manifestLoader = manifestLoader;
        _logger = logger;
    }

    public IReadOnlyList<PluginHealthInfo> GetPluginHealth() => _health.Values.ToList();

    public async Task DiscoverAndRegisterAsync(CancellationToken cancellationToken = default)
    {
        var loadedFromDisk = _assemblyLoader.LoadPluginsFromDirectories(_registry);
        if (loadedFromDisk > 0)
            _logger.LogInformation("Discovered {Count} plugin(s) from disk", loadedFromDisk);

        foreach (var directory in _assemblyLoader.GetPluginDirectories())
        {
            LogManifestIfPresent(directory);
            foreach (var subDirectory in Directory.EnumerateDirectories(directory))
                LogManifestIfPresent(subDirectory);
        }

        foreach (var plugin in _registry.Plugins)
        {
            _health[plugin.Id] = new PluginHealthInfo
            {
                Id = plugin.Id,
                Name = plugin.Name,
                Version = plugin.Version,
                IsInitialized = false,
                IsHealthy = true,
                LastHealthCheckUtc = DateTime.UtcNow
            };
        }

        foreach (var analyzer in _registry.WindowAnalyzers)
            RegisterAnalyzerComponents(analyzer);

        foreach (var provider in _registry.ActionProviders)
        {
            foreach (var action in provider.Actions)
                _componentRegistry.RegisterAction(action);
        }

        foreach (var ruleProvider in _registry.RuleProviders)
        {
            _logger.LogInformation("Rule provider registered: {Name} v{Version}", ruleProvider.Name, ruleProvider.Version);
        }

        await Task.CompletedTask;
    }

    public async Task InitializeAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var plugin in _registry.Plugins)
        {
            try
            {
                await plugin.InitializeAsync(cancellationToken).ConfigureAwait(false);
                UpdateHealth(plugin.Id, true, null);
                _logger.LogInformation("Plugin initialized: {Name} v{Version}", plugin.Name, plugin.Version);
            }
            catch (Exception ex)
            {
                UpdateHealth(plugin.Id, false, ex.Message);
                _logger.LogError(ex, "Plugin initialization failed: {Name}", plugin.Name);
            }
        }
    }

    public async Task ShutdownAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var plugin in _registry.Plugins.Reverse())
        {
            try
            {
                await plugin.ShutdownAsync(cancellationToken).ConfigureAwait(false);
                UpdateHealth(plugin.Id, true, null);
            }
            catch (Exception ex)
            {
                UpdateHealth(plugin.Id, false, ex.Message);
                _logger.LogWarning(ex, "Plugin shutdown failed: {Name}", plugin.Name);
            }
        }
    }

    private void LogManifestIfPresent(string directory)
    {
        var manifest = _manifestLoader.TryReadFromDirectory(directory);
        if (manifest is not null)
            _logger.LogInformation("Plugin manifest loaded: {Name} v{Version}", manifest.Metadata.Name, manifest.Version.Version);
    }

    private void RegisterAnalyzerComponents(IWindowAnalyzer analyzer)
    {
        _logger.LogInformation("Window analyzer registered: {Name}", analyzer.Name);
    }

    private void UpdateHealth(string id, bool healthy, string? error)
    {
        if (_health.TryGetValue(id, out var existing))
        {
            _health[id] = new PluginHealthInfo
            {
                Id = existing.Id,
                Name = existing.Name,
                Version = existing.Version,
                IsInitialized = true,
                IsHealthy = healthy,
                LastError = error,
                LastHealthCheckUtc = DateTime.UtcNow
            };
        }
    }
}
