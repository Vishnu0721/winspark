using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IWhatsAppFetchRelayService
{
    bool IsRelayEnabled { get; }
    bool IsLocalMockRunning { get; }
    event EventHandler? RelayStatusChanged;

    Task<bool> GetRelayEnabledAsync(CancellationToken cancellationToken = default);
    /// <summary>Hosted-service startup: keep relay inactive until the user enables monitoring in UI.</summary>
    Task EnsureRelayInactiveAtStartupAsync(CancellationToken cancellationToken = default);
    Task SetRelayEnabledAsync(bool enabled, bool pollBindingsOnEnable = true, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WhatsAppFetchBindingEntity>> GetBindingsAsync(CancellationToken cancellationToken = default);
    Task SaveBindingAsync(WhatsAppFetchBindingEntity binding, CancellationToken cancellationToken = default);
    Task DeleteBindingAsync(string bindingId, CancellationToken cancellationToken = default);
    Task PauseBindingAsync(string bindingId, CancellationToken cancellationToken = default);
    Task ResumeBindingAsync(string bindingId, CancellationToken cancellationToken = default);
    Task PollBindingNowAsync(string bindingId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRecentMessagesAsync(CancellationToken cancellationToken = default);
    Task InjectTestMessageAsync(string groupName, string messageText, CancellationToken cancellationToken = default);
    Task SyncSchedulerAsync(CancellationToken cancellationToken = default);
    Task ProcessTickAsync(CancellationToken cancellationToken = default);
    Task PollBindingAsync(string bindingId, CancellationToken cancellationToken = default, bool manual = false);
    Task TriggerPollNowAsync(CancellationToken cancellationToken = default);
    Task<string> ExportBindingsJsonAsync(CancellationToken cancellationToken = default);
    Task<int> ImportBindingsJsonAsync(string json, CancellationToken cancellationToken = default);
    string? LastTickHint { get; }
    int GetMockQueuedCount(string groupName);

    /// <summary>Pause poll timers while WhatsApp needs exclusive foreground (scan/verify).</summary>
    void SuspendPolling();
    void ResumePolling();
}
