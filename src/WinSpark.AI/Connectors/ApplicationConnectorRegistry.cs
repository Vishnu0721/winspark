using WinSpark.Domain.Interfaces.Connectors;

namespace WinSpark.AI.Connectors;

/// <summary>
/// Registry for future deep application connectors (WhatsApp, Outlook, Teams, Slack, Telegram).
/// </summary>
public sealed class ApplicationConnectorRegistry : IApplicationConnectorRegistry
{
    private readonly List<IApplicationConnector> _connectors = [];
    private readonly object _lock = new();

    public ApplicationConnectorRegistry(IEnumerable<IApplicationConnector> connectors)
    {
        _connectors.AddRange(connectors);
    }

    public IReadOnlyList<IApplicationConnector> GetConnectors()
    {
        lock (_lock) return _connectors.ToList();
    }

    public IApplicationConnector? GetConnector(string connectorId)
    {
        lock (_lock)
            return _connectors.FirstOrDefault(c => c.ConnectorId.Equals(connectorId, StringComparison.OrdinalIgnoreCase));
    }

    public void RegisterConnector(IApplicationConnector connector)
    {
        lock (_lock)
        {
            if (_connectors.All(c => c.ConnectorId != connector.ConnectorId))
                _connectors.Add(connector);
        }
    }
}
