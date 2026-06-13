using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IConversationReplyAnalyticsService
{
    Task RecordGeneratedAsync(string chatName, string reply, string latestMessage, string intent, bool isDuplicate, CancellationToken cancellationToken = default);
    Task RecordApprovedAsync(string chatName, string originalReply, string finalReply, string intent, CancellationToken cancellationToken = default);
    Task RecordEditedAsync(string chatName, string originalReply, string editedReply, CancellationToken cancellationToken = default);
    Task RecordRejectedAsync(string chatName, string reply, CancellationToken cancellationToken = default);
    Task RecordDuplicateAsync(string chatName, string reply, string reason, CancellationToken cancellationToken = default);
    Task<ConversationReplyAnalyticsSummary> GetSummaryAsync(CancellationToken cancellationToken = default);
}
