using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAIConversationRepository
{
    Task<long> InsertAsync(AIConversationEntity conversation, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AIConversationEntity>> GetBySessionAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default);
    Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default);
}
