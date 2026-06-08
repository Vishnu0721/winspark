namespace WinSpark.Domain.Interfaces.Plugins;

/// <summary>
/// Application-specific plugin for WhatsApp, Outlook, Chrome, Excel, Teams, SAP, etc.
/// </summary>
public interface IApplicationPlugin : IPlugin
{
    IReadOnlyList<string> SupportedProcessNames { get; }
    bool SupportsProcess(string processName);
}
