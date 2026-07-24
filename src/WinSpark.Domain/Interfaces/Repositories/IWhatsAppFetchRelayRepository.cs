using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IWhatsAppFetchRelayRepository
{
    Task<IReadOnlyList<WhatsAppFetchBindingEntity>> GetBindingsAsync(CancellationToken cancellationToken = default);
    Task<WhatsAppFetchBindingEntity?> GetBindingAsync(string bindingId, CancellationToken cancellationToken = default);
    Task UpsertBindingAsync(WhatsAppFetchBindingEntity binding, CancellationToken cancellationToken = default);
    Task DeleteBindingAsync(string bindingId, CancellationToken cancellationToken = default);
    Task UpdateBindingStatusAsync(
        string bindingId,
        string lastFetchState,
        DateTime? lastFetchUtc,
        DateTime? lastSendUtc,
        string lastError,
        CancellationToken cancellationToken = default);
    Task UpdateBindingStatusAsync(
        string bindingId,
        string lastFetchState,
        DateTime? lastFetchUtc,
        DateTime? lastMessageReceivedUtc,
        DateTime? lastSendUtc,
        string lastError,
        CancellationToken cancellationToken = default);

    Task InsertMessageAsync(WhatsAppFetchRelayMessageEntity message, CancellationToken cancellationToken = default);
    Task UpdateMessageAsync(WhatsAppFetchRelayMessageEntity message, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRetryableMessagesAsync(CancellationToken cancellationToken = default);
    /// <summary>Messages stuck in Sending past the stale deadline (Phase 4 queue recovery).</summary>
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetStaleSendingMessagesAsync(CancellationToken cancellationToken = default);
    /// <summary>All messages currently in Sending (active or stale).</summary>
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetSendingMessagesAsync(CancellationToken cancellationToken = default);
    /// <summary>Pending rows left behind after a crash before send started (orphan queue recovery).</summary>
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetOrphanedPendingMessagesAsync(CancellationToken cancellationToken = default);
    Task<bool> WasMessageAlreadyHandledAsync(string bindingId, string? externalId, string contentHash, CancellationToken cancellationToken = default);
    Task<bool> HasInFlightMessageAsync(string bindingId, string? externalId, string contentHash, CancellationToken cancellationToken = default);
    Task<WhatsAppFetchRelayMessageEntity?> FindMessageAsync(string bindingId, string? externalId, string contentHash, CancellationToken cancellationToken = default);
    Task<WhatsAppFetchRelayMessageEntity?> GetMessageByIdAsync(string messageId, CancellationToken cancellationToken = default);
    Task ResetMessageForRetryAsync(string messageId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRecentMessagesAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task IncrementBindingPollCountAsync(string bindingId, CancellationToken cancellationToken = default);
    Task IncrementBindingSentCountAsync(string bindingId, DateTime sentUtc, CancellationToken cancellationToken = default);
    Task SetBindingEnabledAsync(string bindingId, bool enabled, CancellationToken cancellationToken = default);
}
