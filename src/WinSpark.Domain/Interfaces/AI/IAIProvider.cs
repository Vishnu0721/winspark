namespace WinSpark.Domain.Interfaces.AI;

/// <summary>
/// Phase-3 extension point. No implementation in Phase-2.
/// </summary>
public interface IAIProvider
{
    string ProviderId { get; }
    string ProviderName { get; }
    bool IsAvailable { get; }
}
