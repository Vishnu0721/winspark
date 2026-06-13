using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.AI.Services;

public sealed class ConnectorHealthService : IConnectorHealthService
{
    private readonly IApplicationConnectorRegistry _registry;
    private readonly Domain.Interfaces.Engines.IWindowDiscoveryEngine _discoveryEngine;
    private readonly List<ConnectorHealthStatus> _cached = [];
    private readonly object _lock = new();

    public ConnectorHealthService(
        IApplicationConnectorRegistry registry,
        Domain.Interfaces.Engines.IWindowDiscoveryEngine discoveryEngine)
    {
        _registry = registry;
        _discoveryEngine = discoveryEngine;
    }

    public async Task<IReadOnlyList<ConnectorHealthStatus>> GetConnectorStatusesAsync(CancellationToken cancellationToken = default)
    {
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        lock (_lock) return _cached.ToList();
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var statuses = new List<ConnectorHealthStatus>();

        foreach (var connector in _registry.GetConnectors())
        {
            string? error = null;
            bool connected = false;
            string summary = string.Empty;

            try
            {
                var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
                connected = state.IsConnected;
                summary = state.Summary;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                summary = "Health check failed";
            }

            statuses.Add(new ConnectorHealthStatus
            {
                ConnectorId = connector.ConnectorId,
                DisplayName = connector.Platform,
                IsConnected = connected,
                LastScanUtc = DateTime.UtcNow,
                CanRead = connector.IsAvailable,
                CanWrite = connector.IsAvailable,
                CanVerify = connector.IsAvailable,
                LastError = error,
                Summary = summary
            });
        }

        lock (_lock)
        {
            _cached.Clear();
            _cached.AddRange(statuses);
        }
    }
}
