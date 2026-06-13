using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationReplyAnalyticsService : IConversationReplyAnalyticsService
{
    private readonly IConversationReplyAnalyticsRepository _repository;

    public ConversationReplyAnalyticsService(IConversationReplyAnalyticsRepository repository) =>
        _repository = repository;

    public Task RecordGeneratedAsync(string chatName, string reply, string latestMessage, string intent, bool isDuplicate, CancellationToken cancellationToken = default) =>
        InsertAsync(chatName, ConversationReplyAnalyticsEventType.Generated, reply, null, latestMessage, intent, isDuplicate, cancellationToken);

    public Task RecordApprovedAsync(string chatName, string originalReply, string finalReply, string intent, CancellationToken cancellationToken = default) =>
        InsertAsync(chatName, ConversationReplyAnalyticsEventType.Approved, originalReply, finalReply, null, intent, false, cancellationToken);

    public Task RecordEditedAsync(string chatName, string originalReply, string editedReply, CancellationToken cancellationToken = default) =>
        InsertAsync(chatName, ConversationReplyAnalyticsEventType.Edited, originalReply, editedReply, null, null, false, cancellationToken);

    public Task RecordRejectedAsync(string chatName, string reply, CancellationToken cancellationToken = default) =>
        InsertAsync(chatName, ConversationReplyAnalyticsEventType.Rejected, reply, null, null, null, false, cancellationToken);

    public Task RecordDuplicateAsync(string chatName, string reply, string reason, CancellationToken cancellationToken = default) =>
        InsertAsync(chatName, ConversationReplyAnalyticsEventType.Duplicate, reply, reason, null, null, true, cancellationToken);

    public Task<ConversationReplyAnalyticsSummary> GetSummaryAsync(CancellationToken cancellationToken = default) =>
        _repository.GetSummaryAsync(cancellationToken);

    private Task InsertAsync(
        string chatName,
        string eventType,
        string? originalReply,
        string? finalReply,
        string? latestMessage,
        string? intent,
        bool isDuplicate,
        CancellationToken cancellationToken) =>
        _repository.InsertAsync(new ConversationReplyAnalyticsEntity
        {
            ChatName = chatName,
            EventType = eventType,
            OriginalReply = originalReply,
            FinalReply = finalReply,
            LatestMessage = latestMessage,
            Intent = intent,
            IsDuplicate = isDuplicate
        }, cancellationToken);
}
