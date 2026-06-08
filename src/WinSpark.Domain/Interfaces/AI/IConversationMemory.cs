namespace WinSpark.Domain.Interfaces.AI;

public interface IConversationMemory
{
    Task SaveMessageAsync(string sessionId, string role, string content, string providerId, string model, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<(string Role, string Content, DateTime CreatedAtUtc)>> GetRecentMessagesAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default);
    Task ClearSessionAsync(string sessionId, CancellationToken cancellationToken = default);
}
