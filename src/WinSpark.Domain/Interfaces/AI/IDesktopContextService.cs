using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IDesktopContextService
{
    Task<ApplicationIntelligence> AnalyzeApplicationAsync(string processName, string? windowTitle = null, CancellationToken cancellationToken = default);
    Task<ApplicationIntelligence> AnalyzeActiveApplicationAsync(CancellationToken cancellationToken = default);
}
