using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppFetchRelayService : IWhatsAppFetchRelayService
{
    /// <summary>One poll+send cycle at a time — avoids WhatsApp focus fights across groups.</summary>
    private static readonly SemaphoreSlim RelayCycleGate = new(1, 1);

    /// <summary>One retry sweep at a time — prevents duplicate sends from overlapping timer ticks.</summary>
    private static readonly SemaphoreSlim RetrySweepGate = new(1, 1);

    private static readonly JsonSerializerOptions ExportJsonOptions = new() { WriteIndented = true };
    private readonly IWhatsAppFetchRelayRepository _repository;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogRepository _logRepository;
    private readonly IWhatsAppFetchApiClient _apiClient;
    private readonly IWhatsAppGroupSender _groupSender;
    private readonly WhatsAppFetchLocalMockServer _localMock;
    private readonly FetchWebhookBindingScheduler _scheduler;
    private readonly IWhatsAppMonitorActivityService _monitorActivity;
    private readonly ILogger<WhatsAppFetchRelayService> _logger;
    private bool _relayEnabled;

    public string? LastTickHint { get; private set; }

    public WhatsAppFetchRelayService(
        IWhatsAppFetchRelayRepository repository,
        ISettingsRepository settingsRepository,
        ILogRepository logRepository,
        IWhatsAppFetchApiClient apiClient,
        IWhatsAppGroupSender groupSender,
        WhatsAppFetchLocalMockServer localMock,
        FetchWebhookBindingScheduler scheduler,
        IWhatsAppMonitorActivityService monitorActivity,
        ILogger<WhatsAppFetchRelayService> logger)
    {
        _repository = repository;
        _settingsRepository = settingsRepository;
        _logRepository = logRepository;
        _apiClient = apiClient;
        _groupSender = groupSender;
        _localMock = localMock;
        _scheduler = scheduler;
        _monitorActivity = monitorActivity;
        _logger = logger;
        _scheduler.BindingPollRequested += OnBindingPollRequestedAsync;
    }

    public bool IsRelayEnabled => _relayEnabled;
    public bool IsLocalMockRunning => _localMock.IsListening;

    public int GetMockQueuedCount(string groupName) =>
        _localMock.GetQueuedCount(groupName);

    public void SuspendPolling() => _scheduler.SetPollingSuspended(true);

    public void ResumePolling()
    {
        _scheduler.SetPollingSuspended(false);
        if (_relayEnabled)
            _ = SyncSchedulerAsync();
    }

    public event EventHandler? RelayStatusChanged;

    public async Task<bool> GetRelayEnabledAsync(CancellationToken cancellationToken = default)
    {
        var value = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsWhatsAppFetchRelayEnabled, cancellationToken)
            .ConfigureAwait(false);
        return value is "true" or "1";
    }

    public async Task EnsureRelayInactiveAtStartupAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _relayEnabled = false;
        _scheduler.SetRelayEnabled(false);
        _scheduler.SyncBindings(Array.Empty<WhatsAppFetchBindingEntity>());
        await RecoverStaleQueueAsync(cancellationToken).ConfigureAwait(false);
        await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetRelayEnabledAsync(bool enabled, bool pollBindingsOnEnable = true, CancellationToken cancellationToken = default)
    {
        _relayEnabled = enabled;
        _scheduler.SetRelayEnabled(enabled);
        await _settingsRepository.SetValueAsync(
            WinSparkConstants.SettingsWhatsAppFetchRelayEnabled,
            enabled ? "true" : "false",
            cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Fetch-Webhook relay {State}", enabled ? "enabled" : "disabled");
        _monitorActivity.Record(string.Empty, "Monitor", enabled ? "Automation enabled" : "Automation disabled");

        if (enabled)
        {
            await RecoverStaleQueueAsync(cancellationToken).ConfigureAwait(false);
            ResetSendSessionsForEnabledBindings(await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false));
            await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);
            await SyncSchedulerAsync(cancellationToken).ConfigureAwait(false);
            // Deliver recovered Retrying rows even when the webhook already emptied.
            await ProcessRetriesAsync(cancellationToken).ConfigureAwait(false);
            var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
            if (pollBindingsOnEnable)
            {
                foreach (var binding in GetEnabledBindingsOrdered(bindings))
                    await PollBindingAsync(binding.BindingId, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            _scheduler.SyncBindings(Array.Empty<WhatsAppFetchBindingEntity>());
        }

        NotifyStatusChanged();
    }

    /// <summary>
    /// Queue recovery: revive stale Sending and orphaned Pending into Retrying so the
    /// existing retry sweep can deliver them. Never pastes into WhatsApp by itself.
    /// </summary>
    private async Task RecoverStaleQueueAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var revived = 0;

        var staleSending = await _repository.GetStaleSendingMessagesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var message in staleSending)
        {
            if (!WhatsAppFetchSendOutcomeRules.IsStaleSending(
                    message.State, message.NextRetryUtc, message.FetchUtc, now))
            {
                continue;
            }

            await _repository.UpdateMessageAsync(
                PrepareRecoveredRetry(message, "Recovered from stale Sending"),
                cancellationToken).ConfigureAwait(false);
            revived++;
            _logger.LogWarning(
                "Fetch-Webhook queue recovery revived stale Sending (id={MessageId}, binding={BindingId})",
                message.MessageId,
                message.BindingId);
        }

        var orphanedPending = await _repository.GetOrphanedPendingMessagesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var message in orphanedPending)
        {
            await _repository.UpdateMessageAsync(
                PrepareRecoveredRetry(message, "Recovered orphaned Pending"),
                cancellationToken).ConfigureAwait(false);
            revived++;
            _logger.LogWarning(
                "Fetch-Webhook queue recovery revived orphaned Pending (id={MessageId}, binding={BindingId})",
                message.MessageId,
                message.BindingId);
        }

        var stillSending = await _repository.GetSendingMessagesAsync(cancellationToken).ConfigureAwait(false);
        var activeSendingBindings = stillSending
            .Select(m => m.BindingId)
            .ToHashSet(StringComparer.Ordinal);

        var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in bindings)
        {
            var state = binding.LastFetchState?.Trim() ?? string.Empty;
            if (!state.Equals("sending", StringComparison.OrdinalIgnoreCase) &&
                !state.Equals("send-failed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (activeSendingBindings.Contains(binding.BindingId))
                continue;

            await _repository.UpdateBindingStatusAsync(
                    binding.BindingId, "blank", null, null, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        if (revived > 0)
        {
            _monitorActivity.Record(
                string.Empty,
                "Monitor",
                $"Queue recovery — revived {revived} stale send(s)");
            LastTickHint = $"Queue recovery revived {revived} stale send(s) — will retry when Monitor is ON.";
        }

        NotifyStatusChanged();
    }

    /// <summary>
    /// Retrying + due-now so the retry sweep / ProcessRetries can deliver.
    /// Pending alone is a dead-end after the webhook body is already consumed.
    /// </summary>
    private static WhatsAppFetchRelayMessageEntity PrepareRecoveredRetry(
        WhatsAppFetchRelayMessageEntity message,
        string lastError) =>
        message with
        {
            State = WhatsAppFetchRelayMessageState.Retrying,
            NextRetryUtc = DateTime.UtcNow,
            LastError = lastError
        };

    private void ResetSendSessionsForEnabledBindings(IReadOnlyList<WhatsAppFetchBindingEntity> bindings)
    {
        _groupSender.ResetRelaySendTarget();
        foreach (var binding in GetEnabledBindingsOrdered(bindings))
            _groupSender.ResetGroupSendSession(binding.GroupName);
    }

    public Task<IReadOnlyList<WhatsAppFetchBindingEntity>> GetBindingsAsync(CancellationToken cancellationToken = default) =>
        _repository.GetBindingsAsync(cancellationToken);

    public async Task SaveBindingAsync(WhatsAppFetchBindingEntity binding, CancellationToken cancellationToken = default)
    {
        binding = WithNormalizedPollUrl(binding);
        await _repository.UpsertBindingAsync(binding, cancellationToken).ConfigureAwait(false);
        await SyncSchedulerAsync(cancellationToken).ConfigureAwait(false);
        await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);

        NotifyStatusChanged();
    }

    public async Task DeleteBindingAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        var binding = await _repository.GetBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
        _scheduler.StopBinding(bindingId);
        await _repository.DeleteBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
        if (binding is not null)
            _groupSender.ForgetGroupBinding(binding.GroupName);
        _groupSender.ResetRelaySendTarget();
        await SyncSchedulerAsync(cancellationToken).ConfigureAwait(false);
        NotifyStatusChanged();
    }

    public async Task PauseBindingAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        var binding = await _repository.GetBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
        await _repository.SetBindingEnabledAsync(bindingId, false, cancellationToken).ConfigureAwait(false);
        await _repository.UpdateBindingStatusAsync(bindingId, "paused", null, null, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        if (binding is not null)
            _groupSender.ResetGroupSendSession(binding.GroupName);
        await SyncSchedulerAsync(cancellationToken).ConfigureAwait(false);
        NotifyStatusChanged();
    }

    public async Task ResumeBindingAsync(string bindingId, CancellationToken cancellationToken = default)
    {
        await _repository.SetBindingEnabledAsync(bindingId, true, cancellationToken).ConfigureAwait(false);
        var binding = await _repository.GetBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
        if (binding is not null)
            _groupSender.ResetGroupSendSession(binding.GroupName);

        await _repository.UpdateBindingStatusAsync(
                bindingId, "blank", null, null, string.Empty, cancellationToken)
            .ConfigureAwait(false);

        await SyncSchedulerAsync(cancellationToken).ConfigureAwait(false);
        if (binding is not null && _relayEnabled)
        {
            _scheduler.StartOrUpdate(binding.BindingId, binding.PollIntervalSeconds);
            await ProcessRetriesForBindingAsync(binding, cancellationToken).ConfigureAwait(false);
            await PollBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
            LastTickHint = $"Resumed {binding.GroupName.Trim()} — polling active.";
        }

        NotifyStatusChanged();
    }

    public Task PollBindingNowAsync(string bindingId, CancellationToken cancellationToken = default) =>
        PollBindingAsync(bindingId, cancellationToken, manual: true);

    public Task<IReadOnlyList<WhatsAppFetchRelayMessageEntity>> GetRecentMessagesAsync(CancellationToken cancellationToken = default) =>
        _repository.GetRecentMessagesAsync(50, cancellationToken);

    public async Task InjectTestMessageAsync(string groupName, string messageText, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);

        var lines = messageText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count == 0)
            return;

        var targetGroup = groupName.Trim();
        foreach (var line in lines)
            _localMock.InjectMessage(targetGroup, line);

        var queued = _localMock.GetQueuedCount(targetGroup);
        LastTickHint = lines.Count == 1
            ? $"Queued 1 message for {targetGroup} ({queued} pending) — next poll will relay it."
            : $"Queued {lines.Count} messages for {targetGroup} ({queued} pending) — one per poll.";
        NotifyStatusChanged();
    }

    public async Task SyncSchedulerAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
        _scheduler.SyncBindings(_relayEnabled ? bindings : []);
        await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task TriggerPollNowAsync(CancellationToken cancellationToken = default)
    {
        var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in GetEnabledBindingsOrdered(bindings))
            await PollBindingAsync(binding.BindingId, cancellationToken).ConfigureAwait(false);
    }

    public Task ProcessTickAsync(CancellationToken cancellationToken = default) =>
        ProcessRetriesAsync(cancellationToken);

    public async Task PollBindingAsync(string bindingId, CancellationToken cancellationToken = default, bool manual = false)
    {
        if (!_relayEnabled && !manual)
            return;

        await RelayCycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var binding = await _repository.GetBindingAsync(bindingId, cancellationToken).ConfigureAwait(false);
            if (binding is null || !binding.IsEnabled)
                return;

            try
            {
                await EnsureLocalMockForBindingsAsync(cancellationToken).ConfigureAwait(false);
                await ProcessRetriesForBindingAsync(binding, cancellationToken, relayGateHeld: true).ConfigureAwait(false);
                await PollBindingFetchAsync(binding, cancellationToken, relayGateHeld: true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fetch-Webhook poll failed for binding {BindingId}", bindingId);
            }
        }
        finally
        {
            RelayCycleGate.Release();
        }
    }

    private Task OnBindingPollRequestedAsync(string bindingId, CancellationToken cancellationToken) =>
        PollBindingAsync(bindingId, cancellationToken);

    private async Task ProcessRetriesAsync(CancellationToken cancellationToken)
    {
        if (!_relayEnabled)
            return;

        if (!await RetrySweepGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            var retryable = await _repository.GetRetryableMessagesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var message in retryable)
            {
                var binding = await _repository.GetBindingAsync(message.BindingId, cancellationToken).ConfigureAwait(false);
                if (binding is null || !binding.IsEnabled)
                    continue;

                await SendStoredMessageAsync(binding, message, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            RetrySweepGate.Release();
        }
    }

    private async Task ProcessRetriesForBindingAsync(
        WhatsAppFetchBindingEntity binding,
        CancellationToken cancellationToken,
        bool relayGateHeld = false)
    {
        var retryable = await _repository.GetRetryableMessagesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var message in retryable.Where(m => m.BindingId == binding.BindingId))
        {
            if (relayGateHeld)
                await SendStoredMessageCoreAsync(binding, message, cancellationToken).ConfigureAwait(false);
            else
                await SendStoredMessageAsync(binding, message, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<WhatsAppFetchApiResult> FetchPollPayloadAsync(
        WhatsAppFetchBindingEntity binding,
        CancellationToken cancellationToken)
    {
        if (IsLocalhostPollUrl(binding.FetchUrl))
        {
            var local = TryFetchFromLocalMock(binding.FetchUrl, binding.GroupName);
            return local ?? WhatsAppFetchApiResult.Blank("local-queue-empty");
        }

        return await _apiClient.FetchAsync(binding.FetchUrl, binding.ApiKey, cancellationToken)
            .ConfigureAwait(false);
    }

    private WhatsAppFetchApiResult? TryFetchFromLocalMock(string fetchUrl, string fallbackGroupName)
    {
        var groupName = ExtractGroupFromPollUrl(fetchUrl) ?? fallbackGroupName.Trim();
        var body = _localMock.TryDequeueMessage(groupName);
        if (string.IsNullOrWhiteSpace(body))
            return null;

        _logger.LogDebug("Local mock in-process dequeue for {Group} ({Length} chars)", groupName, body.Length);
        return WhatsAppFetchApiClient.ParseBody(body);
    }

    private static string? ExtractGroupFromPollUrl(string fetchUrl)
    {
        if (!Uri.TryCreate(fetchUrl.Trim(), UriKind.Absolute, out var uri))
            return null;

        var path = uri.AbsolutePath.Trim('/');
        const string prefix = "webhook/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var segment = path[prefix.Length..];
        return string.IsNullOrWhiteSpace(segment) ? null : Uri.UnescapeDataString(segment);
    }

    private async Task PollBindingFetchAsync(
        WhatsAppFetchBindingEntity binding,
        CancellationToken cancellationToken,
        bool relayGateHeld = false)
    {
        binding = await EnsureBindingPollUrlAsync(binding, cancellationToken).ConfigureAwait(false);

        await _repository.IncrementBindingPollCountAsync(binding.BindingId, cancellationToken).ConfigureAwait(false);

        var fetch = await FetchPollPayloadAsync(binding, cancellationToken).ConfigureAwait(false);
        var now = DateTime.UtcNow;

        if (fetch.IsError)
        {
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, "error", now, null, null, fetch.ErrorMessage ?? "Fetch error", cancellationToken)
                .ConfigureAwait(false);
            _monitorActivity.Record(binding.GroupName, "Poll", $"Error — {fetch.ErrorMessage}");
            NotifyStatusChanged();
            return;
        }

        if (!fetch.HasMessage || string.IsNullOrWhiteSpace(fetch.Message))
        {
            var queueHint = IsLocalhostPollUrl(binding.FetchUrl)
                ? BuildLocalQueueHint(binding.GroupName)
                : string.Empty;
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, "blank", now, null, null, queueHint, cancellationToken).ConfigureAwait(false);
            if (IsLocalhostPollUrl(binding.FetchUrl))
                LastTickHint = queueHint;

            var queuedForGroup = IsLocalhostPollUrl(binding.FetchUrl)
                ? _localMock.GetQueuedCount(binding.GroupName)
                : 0;
            var pollDetail = queuedForGroup > 0
                ? $"No message — {queuedForGroup} queued for {binding.GroupName}"
                : "No message (HTTP OK, empty body)";
            _monitorActivity.Record(binding.GroupName, "Poll", pollDetail);
            NotifyStatusChanged();
            return;
        }

        await ProcessFetchedMessageForTargetAsync(binding, fetch, now, relayGateHeld, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ProcessFetchedMessageForTargetAsync(
        WhatsAppFetchBindingEntity binding,
        WhatsAppFetchApiResult fetch,
        DateTime now,
        bool relayGateHeld,
        CancellationToken cancellationToken)
    {
        var hash = WhatsAppFetchRelayRepository.ComputeContentHash(fetch.Message);
        var existing = await _repository.FindMessageAsync(binding.BindingId, fetch.ExternalId, hash, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            switch (existing.State)
            {
                case WhatsAppFetchRelayMessageState.Pending:
                case WhatsAppFetchRelayMessageState.Failed:
                case WhatsAppFetchRelayMessageState.Retrying:
                    if (relayGateHeld)
                        await SendStoredMessageCoreAsync(binding, existing with { MessageText = fetch.Message }, cancellationToken)
                            .ConfigureAwait(false);
                    else
                        await SendStoredMessageAsync(binding, existing with { MessageText = fetch.Message }, cancellationToken)
                            .ConfigureAwait(false);
                    return;

                case WhatsAppFetchRelayMessageState.Sending:
                    if (WhatsAppFetchSendOutcomeRules.IsStaleSending(
                            existing.State, existing.NextRetryUtc, existing.FetchUtc, now))
                    {
                        var revived = PrepareRecoveredRetry(
                            existing with { MessageText = fetch.Message },
                            "Recovered from stale Sending");
                        await _repository.UpdateMessageAsync(revived, cancellationToken).ConfigureAwait(false);
                        _logger.LogWarning(
                            "Fetch-Webhook revived stale Sending message for {Group} (id={MessageId})",
                            binding.GroupName,
                            existing.MessageId);
                        _monitorActivity.Record(
                            binding.GroupName,
                            "Poll",
                            "Resuming stale send — retrying delivery");
                        if (relayGateHeld)
                            await SendStoredMessageCoreAsync(binding, revived, cancellationToken).ConfigureAwait(false);
                        else
                            await SendStoredMessageAsync(binding, revived, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    RecordSendSkip(binding.GroupName, "already Sending (in progress)", existing.MessageId);
                    return;

                case WhatsAppFetchRelayMessageState.Sent:
                    if (!string.IsNullOrWhiteSpace(fetch.ExternalId) &&
                        string.Equals(existing.ExternalId, fetch.ExternalId, StringComparison.Ordinal))
                    {
                        _logger.LogInformation(
                            "Fetch-Webhook skipping duplicate external id {ExternalId} for {Group} (already sent)",
                            fetch.ExternalId,
                            binding.GroupName);
                        _monitorActivity.Record(
                            binding.GroupName,
                            "Message",
                            $"Skipped duplicate — already sent (external id {fetch.ExternalId})");
                        await _repository.UpdateBindingStatusAsync(
                            binding.BindingId, "duplicate", now, null, null,
                            $"Already sent (external id {fetch.ExternalId})", cancellationToken).ConfigureAwait(false);
                        NotifyStatusChanged();
                        return;
                    }

                    _logger.LogInformation(
                        "Fetch-Webhook re-delivering message for {Group} (same text fetched again from API)",
                        binding.GroupName);
                    break;
            }
        }

        if (await _repository.HasInFlightMessageAsync(binding.BindingId, fetch.ExternalId, hash, cancellationToken)
                .ConfigureAwait(false))
        {
            var inFlight = await _repository.FindMessageAsync(binding.BindingId, fetch.ExternalId, hash, cancellationToken)
                .ConfigureAwait(false);
            if (inFlight is not null &&
                inFlight.State is WhatsAppFetchRelayMessageState.Pending or WhatsAppFetchRelayMessageState.Sending)
            {
                if (relayGateHeld)
                    await SendStoredMessageCoreAsync(binding, inFlight with { MessageText = fetch.Message }, cancellationToken)
                        .ConfigureAwait(false);
                else
                    await SendStoredMessageAsync(binding, inFlight with { MessageText = fetch.Message }, cancellationToken)
                        .ConfigureAwait(false);
                return;
            }

            _logger.LogWarning(
                "Fetch-Webhook duplicate in-flight hash for {Group} — message consumed from API without resend",
                binding.GroupName);
            _monitorActivity.Record(
                binding.GroupName,
                "Message",
                "Skipped duplicate — same message already being processed");
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, "duplicate", now, null, null,
                "Same message already being processed", cancellationToken).ConfigureAwait(false);
            NotifyStatusChanged();
            return;
        }

        var stored = new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = fetch.ExternalId,
            MessageText = fetch.Message,
            ContentHash = hash,
            State = WhatsAppFetchRelayMessageState.Pending,
            FetchUtc = now,
            ParseStrategy = fetch.ParseStrategy
        };

        await _repository.InsertMessageAsync(stored, cancellationToken).ConfigureAwait(false);
        await _repository.UpdateBindingStatusAsync(
            binding.BindingId, "message", now, now, null, string.Empty, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Fetch-Webhook stored message for {Group} via {Strategy} ({Length} chars)",
            binding.GroupName,
            fetch.ParseStrategy,
            fetch.Message.Length);
        _monitorActivity.Record(
            binding.GroupName,
            "Message",
            $"Received ({fetch.Message.Length} chars) — sending to WhatsApp");

        if (relayGateHeld)
            await SendStoredMessageCoreAsync(binding, stored, cancellationToken).ConfigureAwait(false);
        else
            await SendStoredMessageAsync(binding, stored, cancellationToken).ConfigureAwait(false);
    }

    private static List<WhatsAppFetchBindingEntity> GetEnabledBindingsOrdered(
        IReadOnlyList<WhatsAppFetchBindingEntity> bindings) =>
        bindings
            .Where(b => b.IsEnabled)
            .OrderBy(b => b.GroupName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private async Task SendStoredMessageAsync(
        WhatsAppFetchBindingEntity binding,
        WhatsAppFetchRelayMessageEntity message,
        CancellationToken cancellationToken)
    {
        if (message.AttemptCount >= FetchWebhookDefaults.MaxSendAttempts)
        {
            RecordSendSkip(
                binding.GroupName,
                $"max attempts reached ({message.AttemptCount}/{FetchWebhookDefaults.MaxSendAttempts})",
                message.MessageId);
            return;
        }

        await RelayCycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendStoredMessageCoreAsync(binding, message, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RelayCycleGate.Release();
        }
    }

    private void RecordSendSkip(string groupName, string reason, string? messageId = null)
    {
        _logger.LogInformation(
            "Fetch-Webhook send skipped for {Group}: {Reason} (id={MessageId})",
            groupName,
            reason,
            messageId ?? "n/a");
        _monitorActivity.Record(groupName, "Send", $"Skipped — {reason}");
    }

    private async Task SendStoredMessageCoreAsync(
        WhatsAppFetchBindingEntity binding,
        WhatsAppFetchRelayMessageEntity message,
        CancellationToken cancellationToken)
    {
        var current = await _repository.GetMessageByIdAsync(message.MessageId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            RecordSendSkip(binding.GroupName, "message not found in queue", message.MessageId);
            return;
        }

        if (current.State is WhatsAppFetchRelayMessageState.Sent)
        {
            RecordSendSkip(binding.GroupName, $"already {current.State}", current.MessageId);
            return;
        }

        if (current.State is WhatsAppFetchRelayMessageState.Sending)
        {
            if (!WhatsAppFetchSendOutcomeRules.IsStaleSending(
                    current.State, current.NextRetryUtc, current.FetchUtc, DateTime.UtcNow))
            {
                RecordSendSkip(binding.GroupName, "already Sending (in progress)", current.MessageId);
                return;
            }

            current = PrepareRecoveredRetry(current, "Recovered from stale Sending");
            await _repository.UpdateMessageAsync(current, cancellationToken).ConfigureAwait(false);
            _logger.LogWarning(
                "Fetch-Webhook revived stale Sending message for {Group} (id={MessageId})",
                binding.GroupName,
                current.MessageId);
            _monitorActivity.Record(
                binding.GroupName,
                "Send",
                "Resuming stale send — retrying delivery");
        }

        if (current.AttemptCount >= FetchWebhookDefaults.MaxSendAttempts)
        {
            RecordSendSkip(
                binding.GroupName,
                $"max attempts reached ({current.AttemptCount}/{FetchWebhookDefaults.MaxSendAttempts})",
                current.MessageId);
            return;
        }

        var messageText = !string.IsNullOrWhiteSpace(message.MessageText) ? message.MessageText : current.MessageText;
        message = current with { MessageText = messageText };

        if (message.AttemptCount >= FetchWebhookDefaults.MaxSendAttempts)
        {
            RecordSendSkip(
                binding.GroupName,
                $"max attempts reached ({message.AttemptCount}/{FetchWebhookDefaults.MaxSendAttempts})",
                message.MessageId);
            return;
        }

        var attempt = message.AttemptCount + 1;
        var sending = message with
        {
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = attempt,
            // Deadline for Phase 3 stale recovery — must exceed one normal send.
            NextRetryUtc = DateTime.UtcNow.AddSeconds(FetchWebhookDefaults.SendingStaleSeconds)
        };
        await _repository.UpdateMessageAsync(sending, cancellationToken).ConfigureAwait(false);
        await _repository.UpdateBindingStatusAsync(
            binding.BindingId, "sending", null, null, null, string.Empty, cancellationToken).ConfigureAwait(false);
        NotifyStatusChanged();

        _monitorActivity.Record(
            binding.GroupName,
            "Send",
            "Attempting delivery for queued message");

        var result = await _groupSender.SendToGroupAsync(binding.GroupName, message.MessageText, cancellationToken)
            .ConfigureAwait(false);

        if (result.Outcome != WhatsAppSendOutcome.Failed)
        {
            var sentUtc = DateTime.UtcNow;
            await _repository.UpdateMessageAsync(sending with
            {
                State = WhatsAppFetchRelayMessageState.Sent,
                SentUtc = sentUtc,
                LastError = string.Empty
            }, cancellationToken).ConfigureAwait(false);

            await _repository.IncrementBindingSentCountAsync(binding.BindingId, sentUtc, cancellationToken)
                .ConfigureAwait(false);

            var fetchState = WhatsAppFetchSendOutcomeRules.BindingFetchState(result.Outcome);
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, fetchState, null, null, sentUtc, result.Status, cancellationToken).ConfigureAwait(false);

            await _logRepository.InsertAsync(new LogEntity
            {
                Level = "Information",
                Source = nameof(WhatsAppFetchRelayService),
                Message = $"Fetch-Webhook sent to {binding.GroupName}: {Truncate(message.MessageText, 120)}",
                TimestampUtc = sentUtc
            }, cancellationToken).ConfigureAwait(false);

            _monitorActivity.Record(
                binding.GroupName,
                "Send",
                WhatsAppFetchSendOutcomeRules.ActivityLogMessage(result.Outcome, result.Status));

            _logger.LogInformation(
                "Fetch-Webhook send outcome {Outcome} for {Group}",
                result.Outcome,
                binding.GroupName);
            NotifyStatusChanged();
            return;
        }

        var reason = result.FailureReason;
        _logger.LogWarning("Fetch-Webhook send failed for {Group} (attempt {Attempt}): {Reason}",
            binding.GroupName, attempt, reason);
        _monitorActivity.Record(binding.GroupName, "Send", $"Failed (attempt {attempt}) — {reason}");

        if (attempt >= FetchWebhookDefaults.MaxSendAttempts)
        {
            await _repository.UpdateMessageAsync(sending with
            {
                State = WhatsAppFetchRelayMessageState.Failed,
                LastError = reason
            }, cancellationToken).ConfigureAwait(false);
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, "send-failed", null, null, null, reason, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var nextRetry = DateTime.UtcNow.AddSeconds(FetchWebhookDefaults.RetryDelaySeconds);
            await _repository.UpdateMessageAsync(sending with
            {
                State = WhatsAppFetchRelayMessageState.Retrying,
                LastError = reason,
                NextRetryUtc = nextRetry
            }, cancellationToken).ConfigureAwait(false);
            await _repository.UpdateBindingStatusAsync(
                binding.BindingId, "retrying", null, null, null, reason, cancellationToken).ConfigureAwait(false);
        }

        NotifyStatusChanged();
    }

    private void NotifyStatusChanged() => RelayStatusChanged?.Invoke(this, EventArgs.Empty);

    private async Task EnsureLocalMockForBindingsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _localMock.EnsureStarted(FetchWebhookDefaults.MockPort);

        var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
        var enabledGroups = GetEnabledBindingsOrdered(bindings)
            .Select(b => b.GroupName.Trim())
            .Where(g => g.Length > 0)
            .ToList();

        LastTickHint = _localMock.IsListening
            ? enabledGroups.Count switch
            {
                0 => "Local mock API ready — add at least one enabled chat binding.",
                1 => $"Local mock API ready — POST {FetchWebhookDefaults.MockInjectUrlForGroup(enabledGroups[0])} → {enabledGroups[0]}",
                _ => $"Local mock API ready — each chat has its own queue. Example: POST {FetchWebhookDefaults.MockInjectUrlForGroup(enabledGroups[0])}"
            }
            : "Local mock API failed to start on port 5001 — restart WinSpark (close all instances first).";
    }

    private async Task<WhatsAppFetchBindingEntity> EnsureBindingPollUrlAsync(
        WhatsAppFetchBindingEntity binding,
        CancellationToken cancellationToken)
    {
        var normalized = FetchWebhookUrlNormalizer.NormalizePollUrl(binding.FetchUrl, binding.GroupName);
        if (string.Equals(normalized, binding.FetchUrl, StringComparison.Ordinal))
            return binding;

        _logger.LogInformation(
            "Fixed poll URL for group {Group}: {Old} → {New}",
            binding.GroupName,
            binding.FetchUrl,
            normalized);

        var fixedBinding = WithPollUrl(binding, normalized);
        await _repository.UpsertBindingAsync(fixedBinding, cancellationToken).ConfigureAwait(false);
        return fixedBinding;
    }

    private static WhatsAppFetchBindingEntity WithNormalizedPollUrl(WhatsAppFetchBindingEntity binding)
    {
        var normalized = FetchWebhookUrlNormalizer.NormalizePollUrl(binding.FetchUrl, binding.GroupName);
        return string.Equals(normalized, binding.FetchUrl, StringComparison.Ordinal)
            ? binding
            : WithPollUrl(binding, normalized);
    }

    private static WhatsAppFetchBindingEntity WithPollUrl(WhatsAppFetchBindingEntity binding, string pollUrl) =>
        new()
        {
            BindingId = binding.BindingId,
            GroupName = binding.GroupName,
            FetchUrl = pollUrl,
            ApiKey = binding.ApiKey,
            PollIntervalSeconds = binding.PollIntervalSeconds,
            IsEnabled = binding.IsEnabled,
            LastFetchUtc = binding.LastFetchUtc,
            LastFetchState = binding.LastFetchState,
            LastMessageReceivedUtc = binding.LastMessageReceivedUtc,
            LastSendUtc = binding.LastSendUtc,
            TotalPolls = binding.TotalPolls,
            TotalSent = binding.TotalSent,
            LastError = binding.LastError,
            CreatedAtUtc = binding.CreatedAtUtc,
            UpdatedAtUtc = binding.UpdatedAtUtc
        };

    private string BuildLocalQueueHint(string groupName)
    {
        var queued = _localMock.GetQueuedCount(groupName);
        return queued > 0
            ? $"{queued} message(s) queued — next poll will send one"
            : "Queue empty";
    }

    private static bool IsLocalhostPollUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;

        return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> ExportBindingsJsonAsync(CancellationToken cancellationToken = default)
    {
        var bindings = await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false);
        var file = new FetchBindingsExportFile
        {
            Bindings = bindings.Select(b => new FetchBindingExportDto
            {
                GroupName = b.GroupName,
                FetchUrl = b.FetchUrl,
                ApiKey = b.ApiKey,
                PollIntervalSeconds = b.PollIntervalSeconds,
                IsEnabled = b.IsEnabled
            }).ToList()
        };
        return JsonSerializer.Serialize(file, ExportJsonOptions);
    }

    public async Task<int> ImportBindingsJsonAsync(string json, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
            return 0;

        var file = JsonSerializer.Deserialize<FetchBindingsExportFile>(json);
        if (file?.Bindings is null || file.Bindings.Count == 0)
            return 0;

        var imported = 0;
        foreach (var dto in file.Bindings)
        {
            if (string.IsNullOrWhiteSpace(dto.GroupName) || string.IsNullOrWhiteSpace(dto.FetchUrl))
                continue;

            var groupName = dto.GroupName.Trim();
            var pollUrl = FetchWebhookUrlNormalizer.NormalizePollUrl(dto.FetchUrl, groupName);
            if (!FetchWebhookUrlNormalizer.TryValidatePollUrl(pollUrl, out _))
                continue;

            var existing = (await _repository.GetBindingsAsync(cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(b => b.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase));

            await SaveBindingAsync(new WhatsAppFetchBindingEntity
            {
                BindingId = existing?.BindingId ?? Guid.NewGuid().ToString("N"),
                GroupName = groupName,
                FetchUrl = pollUrl,
                ApiKey = dto.ApiKey?.Trim() ?? string.Empty,
                PollIntervalSeconds = dto.PollIntervalSeconds > 0
                    ? Math.Max(FetchWebhookDefaults.MinPollIntervalSeconds, dto.PollIntervalSeconds)
                    : FetchWebhookDefaults.DefaultPollIntervalSeconds,
                IsEnabled = dto.IsEnabled
            }, cancellationToken).ConfigureAwait(false);
            imported++;
        }

        return imported;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
