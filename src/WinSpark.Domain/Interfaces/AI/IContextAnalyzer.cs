using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.AI;

/// <summary>
/// Phase-3 extension point. No implementation in Phase-2.
/// </summary>
public interface IContextAnalyzer
{
    string AnalyzerId { get; }
    Task<object?> AnalyzeContextAsync(AutomationContext context, CancellationToken cancellationToken = default);
}
