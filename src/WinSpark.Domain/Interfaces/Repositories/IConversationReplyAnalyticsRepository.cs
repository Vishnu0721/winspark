using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IConversationReplyAnalyticsRepository
{
    Task<long> InsertAsync(ConversationReplyAnalyticsEntity entity, CancellationToken cancellationToken = default);
    Task<ConversationReplyAnalyticsSummary> GetSummaryAsync(CancellationToken cancellationToken = default);
}
