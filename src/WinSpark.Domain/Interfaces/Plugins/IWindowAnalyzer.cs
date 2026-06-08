using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Plugins;

/// <summary>
/// Plugin contract for extending window analysis (e.g., app-specific intelligence in Phase-2).
/// </summary>
public interface IWindowAnalyzer : IPlugin
{
    bool CanAnalyze(WindowInfo window);
    Task<WindowIntelligenceResult> AnalyzeAsync(WindowInfo window, CancellationToken cancellationToken = default);
}
