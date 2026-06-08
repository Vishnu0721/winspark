using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class PluginAssemblyLoader
{
    private readonly ILogger<PluginAssemblyLoader> _logger;

    public PluginAssemblyLoader(ILogger<PluginAssemblyLoader> logger) => _logger = logger;

    public IReadOnlyList<string> GetPluginDirectories()
    {
        var paths = new List<string>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        paths.Add(Path.Combine(localAppData, "winSpark", "plugins"));

        var baseDir = AppContext.BaseDirectory;
        paths.Add(Path.Combine(baseDir, "plugins"));

        return paths.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public int LoadPluginsFromDirectories(IPluginRegistry registry)
    {
        var loaded = 0;
        foreach (var directory in GetPluginDirectories())
        {
            foreach (var dll in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    loaded += LoadAssembly(registry, dll);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to load plugin assembly {Assembly}", dll);
                }
            }
        }

        return loaded;
    }

    private int LoadAssembly(IPluginRegistry registry, string assemblyPath)
    {
        var assemblyName = AssemblyName.GetAssemblyName(assemblyPath);
        var loadContext = new PluginLoadContext(assemblyPath);
        var assembly = loadContext.LoadFromAssemblyName(assemblyName);
        var count = 0;

        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
        {
            if (!typeof(IPlugin).IsAssignableFrom(type))
                continue;

            if (Activator.CreateInstance(type) is not IPlugin plugin)
                continue;

            if (plugin is IApplicationPlugin appPlugin)
                registry.RegisterPluginComponents(appPlugin);
            else
                registry.RegisterPlugin(plugin);
            _logger.LogInformation("Loaded plugin {Name} v{Version} from {Path}", plugin.Name, plugin.Version, assemblyPath);
            count++;
        }

        return count;
    }

    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;

        public PluginLoadContext(string pluginPath) : base(isCollectible: false)
            => _resolver = new AssemblyDependencyResolver(pluginPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}
