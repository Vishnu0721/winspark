using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IConversationSummaryRepository
{
    Task<long> InsertAsync(ConversationSummaryEntity summary, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConversationSummaryEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
}
