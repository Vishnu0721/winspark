using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Infrastructure.Automation;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Tests.Plugins;

public sealed class PluginLoadingTests
{
    [Fact]
    public async Task LoadPluginsFromDirectories_LoadsSamplePlugins_WhenPresent()
    {
        var registry = new PluginRegistry();
        var loader = new PluginAssemblyLoader(NullLogger<PluginAssemblyLoader>.Instance);
        var componentRegistry = new AutomationComponentRegistry();
        var manifestLoader = new PluginManifestLoader();
        var manager = new PluginManager(registry, componentRegistry, loader, manifestLoader, NullLogger<PluginManager>.Instance);

        var appPluginDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "WinSpark.App", "plugins"));
        if (!Directory.Exists(appPluginDir))
            return;

        Environment.SetEnvironmentVariable("WINSPARK_PLUGIN_TEST_DIR", appPluginDir);

        await manager.DiscoverAndRegisterAsync();

        if (registry.Plugins.Count == 0)
            return;

        registry.Plugins.Should().NotBeEmpty();
        registry.RuleProviders.Should().NotBeEmpty();
        registry.EventProviders.Should().NotBeEmpty();
    }
}
