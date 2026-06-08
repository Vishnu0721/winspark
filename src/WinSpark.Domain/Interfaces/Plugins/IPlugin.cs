namespace WinSpark.Domain.Interfaces.Plugins;

/// <summary>
/// Base contract for all winSpark plugins. Phase-2/3 will load plugin assemblies dynamically.
/// </summary>
public interface IPlugin
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Description { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task ShutdownAsync(CancellationToken cancellationToken = default);
}
