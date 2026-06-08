using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.AI.Memory;

public sealed class AIMemoryService : IAIMemoryService
{
    private readonly IAIConversationRepository _conversationRepository;
    private readonly IAIMemoryRepository _memoryRepository;

    public AIMemoryService(IAIConversationRepository conversationRepository, IAIMemoryRepository memoryRepository)
    {
        _conversationRepository = conversationRepository;
        _memoryRepository = memoryRepository;
    }

    public async Task SaveMessageAsync(string sessionId, string role, string content, string providerId, string model, CancellationToken cancellationToken = default)
    {
        await _conversationRepository.InsertAsync(new Domain.Entities.AIConversationEntity
        {
            SessionId = sessionId,
            Role = role,
            Content = content,
            ProviderId = providerId,
            Model = model,
            CreatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<(string Role, string Content, DateTime CreatedAtUtc)>> GetRecentMessagesAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default)
    {
        var messages = await _conversationRepository.GetBySessionAsync(sessionId, limit, cancellationToken).ConfigureAwait(false);
        return messages.Select(m => (m.Role, m.Content, m.CreatedAtUtc)).ToList();
    }

    public Task ClearSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _conversationRepository.DeleteSessionAsync(sessionId, cancellationToken);

    public async Task SaveMemoryAsync(AIMemoryKind kind, string key, string contentJson, CancellationToken cancellationToken = default)
    {
        await _memoryRepository.UpsertAsync(new Domain.Entities.AIMemoryEntity
        {
            MemoryKind = kind.ToString(),
            Key = key,
            ContentJson = contentJson,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> GetMemoryAsync(AIMemoryKind kind, string key, CancellationToken cancellationToken = default)
    {
        var memory = await _memoryRepository.GetByKindAndKeyAsync(kind.ToString(), key, cancellationToken).ConfigureAwait(false);
        return memory?.ContentJson;
    }

    public async Task<IReadOnlyList<(string Key, string ContentJson, DateTime UpdatedAtUtc)>> GetRecentMemoriesAsync(AIMemoryKind kind, int limit = 50, CancellationToken cancellationToken = default)
    {
        var memories = await _memoryRepository.GetByKindAsync(kind.ToString(), limit, cancellationToken).ConfigureAwait(false);
        return memories.Select(m => (m.Key, m.ContentJson, m.UpdatedAtUtc)).ToList();
    }
}
