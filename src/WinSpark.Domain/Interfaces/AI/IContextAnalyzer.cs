using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.AI;

public interface IContextAnalyzer
{
    string AnalyzerId { get; }
    Task<DesktopContext> AnalyzeContextAsync(AutomationContext context, CancellationToken cancellationToken = default);
}
