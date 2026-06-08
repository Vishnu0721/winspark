using System.Reflection;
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

        foreach (var path in paths)
            Directory.CreateDirectory(path);

        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public int LoadPluginsFromDirectories(IPluginRegistry registry)
    {
        var loaded = 0;
        foreach (var directory in GetPluginDirectories())
        {
            loaded += LoadFromDirectory(registry, directory);

            foreach (var subDirectory in Directory.EnumerateDirectories(directory))
                loaded += LoadFromDirectory(registry, subDirectory);
        }

        return loaded;
    }

    private int LoadFromDirectory(IPluginRegistry registry, string directory)
    {
        var loaded = 0;
        foreach (var dll in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(dll);
            if (fileName.StartsWith("WinSpark.", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                loaded += LoadAssembly(registry, dll);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load plugin assembly {Assembly}", dll);
            }
        }

        return loaded;
    }

    private int LoadAssembly(IPluginRegistry registry, string assemblyPath)
    {
        var assembly = Assembly.LoadFrom(assemblyPath);
        var count = 0;

        IEnumerable<Type> types;
        try
        {
            types = assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false });
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is { IsClass: true, IsAbstract: false })!;
            foreach (var loaderEx in ex.LoaderExceptions)
                _logger.LogWarning(loaderEx, "Type load warning for {Assembly}", assemblyPath);
        }

        foreach (var type in types)
        {
            if (!typeof(IPlugin).IsAssignableFrom(type))
                continue;

            try
            {
                if (Activator.CreateInstance(type) is not IPlugin plugin)
                    continue;

                if (plugin is IApplicationPlugin appPlugin)
                    registry.RegisterPluginComponents(appPlugin);
                else
                    registry.RegisterPlugin(plugin);
                _logger.LogInformation("Loaded plugin {Name} v{Version} from {Path}", plugin.Name, plugin.Version, assemblyPath);
                count++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to instantiate plugin type {Type} from {Assembly}", type.FullName, assemblyPath);
            }
        }

        if (count == 0)
            _logger.LogDebug("No plugin types found in {Assembly}", assemblyPath);

        return count;
    }
}
