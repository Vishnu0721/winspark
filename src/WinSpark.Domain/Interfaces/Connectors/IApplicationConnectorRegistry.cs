namespace WinSpark.Domain.Interfaces.Connectors;

public interface IApplicationConnectorRegistry
{
    IReadOnlyList<IApplicationConnector> GetConnectors();
    IApplicationConnector? GetConnector(string connectorId);
    void RegisterConnector(IApplicationConnector connector);
}
