using WinSpark.Domain.Interfaces.Plugins;

namespace WinSpark.Domain.Interfaces.Services;

public interface IPluginManager
{
    IReadOnlyList<PluginHealthInfo> GetPluginHealth();
    Task InitializeAllAsync(CancellationToken cancellationToken = default);
    Task ShutdownAllAsync(CancellationToken cancellationToken = default);
    Task DiscoverAndRegisterAsync(CancellationToken cancellationToken = default);
}

public sealed class PluginHealthInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public bool IsInitialized { get; init; }
    public bool IsHealthy { get; init; }
    public string? LastError { get; init; }
    public DateTime? LastHealthCheckUtc { get; init; }
}
