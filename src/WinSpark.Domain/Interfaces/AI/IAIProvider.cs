using WinSpark.Domain.Enums;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IAIProvider
{
    string ProviderId { get; }
    string ProviderName { get; }
    AIProviderKind Kind { get; }
    bool IsAvailable { get; }
    Task<ProviderHealthStatus> GetHealthAsync(CancellationToken cancellationToken = default);
}
