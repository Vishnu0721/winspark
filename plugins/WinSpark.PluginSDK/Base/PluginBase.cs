using WinSpark.Domain.Interfaces.Plugins;

namespace WinSpark.PluginSDK.Base;

/// <summary>
/// Base implementation of <see cref="IPlugin"/> with sensible defaults for lifecycle hooks.
/// </summary>
public abstract class PluginBase : IPlugin
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Version { get; }
    public virtual string Description => string.Empty;

    public virtual Task InitializeAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public virtual Task ShutdownAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
