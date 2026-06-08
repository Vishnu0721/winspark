using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Interfaces.AI;

public interface IAIMemoryService : IConversationMemory
{
    Task SaveMemoryAsync(AIMemoryKind kind, string key, string contentJson, CancellationToken cancellationToken = default);
    Task<string?> GetMemoryAsync(AIMemoryKind kind, string key, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<(string Key, string ContentJson, DateTime UpdatedAtUtc)>> GetRecentMemoriesAsync(AIMemoryKind kind, int limit = 50, CancellationToken cancellationToken = default);
}
