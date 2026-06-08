using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Plugins;

/// <summary>
/// Plugin contract for future automation actions. Phase-1 is read-only; no providers are registered.
/// </summary>
public interface IAutomationProvider : IPlugin
{
    bool CanAutomate(WindowInfo window);
    Task<bool> ExecuteActionAsync(string actionName, WindowInfo window, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default);
    IReadOnlyList<string> SupportedActions { get; }
}
