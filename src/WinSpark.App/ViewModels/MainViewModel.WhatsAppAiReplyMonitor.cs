using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace WinSpark.App.ViewModels;

/// <summary>
/// AI-reply mode: after send, poll the same chat every 10s for a new incoming message.
/// Separate from multi-chat Auto Queue — does not change webhook send/paste paths.
/// </summary>
public partial class MainViewModel
{
    private static readonly TimeSpan AiReplyMonitorInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AiReplyMonitorProbeDelay = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _aiReplyMonitorLock = new(1, 1);
    private DispatcherTimer? _aiReplyMonitorTimer;
    private string? _aiReplyMonitorChatName;
    private string? _aiReplyMonitorLastIncomingKey;
    private string? _aiReplyMonitorInFlightIncomingKey;
    private int _aiReplyMonitorProbeGeneration;

    /// <summary>When on, after Approve &amp; Send keeps watching this chat for new messages.</summary>
    [ObservableProperty] private bool _isWhatsAppAiReplyMonitorEnabled = true;

    /// <summary>When on, sends the draft automatically after Analyze (manual or monitor).</summary>
    [ObservableProperty] private bool _isWhatsAppAiAutoSendEnabled;

    [ObservableProperty] private string _whatsAppAiReplyMonitorStatus =
        "After send, monitors this chat every 10s for a new message.";

    partial void OnIsWhatsAppAiReplyMonitorEnabledChanged(bool value)
    {
        if (!value)
            PauseWhatsAppAiReplyMonitor();
        else
            TryResumeWhatsAppAiReplyMonitor();
    }

    partial void OnIsWhatsAppAiAutoSendEnabledChanged(bool value) =>
        OnPropertyChanged(nameof(WhatsAppMonitorIntroText));

    internal void StopWhatsAppAiReplyMonitorOnWebhookMode()
    {
        if (_aiReplyMonitorTimer is not null || !string.IsNullOrWhiteSpace(_aiReplyMonitorChatName))
            ResetWhatsAppAiReplyMonitor();
    }

    internal void RecordAiReplyHandledIncoming(string incomingMessage)
    {
        if (string.IsNullOrWhiteSpace(incomingMessage))
            return;

        _aiReplyMonitorLastIncomingKey = NormalizeIncomingMessageKey(incomingMessage);
        ClearAiReplyMonitorInFlightIncoming();
    }

    internal void SetAiReplyMonitorInFlightIncoming(string incomingMessage)
    {
        if (string.IsNullOrWhiteSpace(incomingMessage))
            return;

        _aiReplyMonitorInFlightIncomingKey = NormalizeIncomingMessageKey(incomingMessage);
    }

    internal void ClearAiReplyMonitorInFlightIncoming() =>
        _aiReplyMonitorInFlightIncomingKey = null;

    private bool ShouldSkipAiReplyForIncoming(string? latestIncoming)
    {
        if (string.IsNullOrWhiteSpace(latestIncoming))
            return false;

        if (IsDuplicateAiHandledIncoming(latestIncoming))
            return true;

        return !string.IsNullOrWhiteSpace(_aiReplyMonitorInFlightIncomingKey) &&
               IncomingMessagesMatch(_aiReplyMonitorInFlightIncomingKey, latestIncoming);
    }

    private bool IsDuplicateAiHandledIncoming(string? latestIncoming)
    {
        if (string.IsNullOrWhiteSpace(_aiReplyMonitorLastIncomingKey) ||
            string.IsNullOrWhiteSpace(latestIncoming))
            return false;

        return IncomingMessagesMatch(_aiReplyMonitorLastIncomingKey, latestIncoming);
    }

    internal void StartWhatsAppAiReplyMonitorAfterSend(string chatName, string repliedToIncomingMessage)
    {
        RecordAiReplyHandledIncoming(repliedToIncomingMessage);

        if (!IsWhatsAppAiReplyMonitorEnabled || !IsWhatsAppAiReplySelected)
            return;

        StartWhatsAppAiReplyMonitor(chatName);
    }

    private void TryResumeWhatsAppAiReplyMonitor()
    {
        if (string.IsNullOrWhiteSpace(_aiReplyMonitorChatName))
            return;

        if (string.IsNullOrWhiteSpace(_aiReplyMonitorLastIncomingKey))
        {
            var key = FindAwaitingSenderReplyKey(_aiReplyMonitorChatName);
            if (key is not null &&
                _awaitingSenderReplyByChat.TryGetValue(key, out var prior) &&
                !string.IsNullOrWhiteSpace(prior))
            {
                _aiReplyMonitorLastIncomingKey = prior;
            }
        }

        if (string.IsNullOrWhiteSpace(_aiReplyMonitorLastIncomingKey))
        {
            WhatsAppAiReplyMonitorStatus =
                "Send a reply first — monitor starts after Approve & Send.";
            return;
        }

        StartWhatsAppAiReplyMonitor(_aiReplyMonitorChatName);
    }

    private void StartWhatsAppAiReplyMonitor(string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        _aiReplyMonitorChatName = chatName.Trim();
        _aiReplyMonitorTimer ??= new DispatcherTimer { Interval = AiReplyMonitorInterval };
        _aiReplyMonitorTimer.Tick -= OnWhatsAppAiReplyMonitorTick;
        _aiReplyMonitorTimer.Tick += OnWhatsAppAiReplyMonitorTick;
        if (!_aiReplyMonitorTimer.IsEnabled)
            _aiReplyMonitorTimer.Start();

        WhatsAppAiReplyMonitorStatus =
            $"Monitoring '{_aiReplyMonitorChatName}' every 10s for a new message…";
        _logger.LogInformation("AI reply monitor started for {ChatName}", _aiReplyMonitorChatName);
        ScheduleWhatsAppAiReplyMonitorProbe();
    }

    private void ScheduleWhatsAppAiReplyMonitorProbe()
    {
        var generation = Interlocked.Increment(ref _aiReplyMonitorProbeGeneration);
        _ = Task.Run(async () =>
        {
            await Task.Delay(AiReplyMonitorProbeDelay).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _aiReplyMonitorProbeGeneration))
                return;

            await RunWhatsAppAiReplyMonitorTickAsync().ConfigureAwait(false);
        });
    }

    /// <summary>Stop timer only — keeps chat/key so the user can re-enable monitor.</summary>
    private void PauseWhatsAppAiReplyMonitor()
    {
        Interlocked.Increment(ref _aiReplyMonitorProbeGeneration);
        if (_aiReplyMonitorTimer is not null)
        {
            _aiReplyMonitorTimer.Stop();
            _aiReplyMonitorTimer.Tick -= OnWhatsAppAiReplyMonitorTick;
        }

        WhatsAppAiReplyMonitorStatus = IsWhatsAppAiReplyMonitorEnabled
            ? "After send, monitors this chat every 10s for a new message."
            : "Reply monitor off — enable to watch for new messages after send.";
    }

    internal void ResetWhatsAppAiReplyMonitor()
    {
        PauseWhatsAppAiReplyMonitor();
        _aiReplyMonitorChatName = null;
        _aiReplyMonitorLastIncomingKey = null;
        ClearAiReplyMonitorInFlightIncoming();
    }

    private void StopWhatsAppAiReplyMonitorTimer() =>
        ResetWhatsAppAiReplyMonitor();

    private void OnWhatsAppAiReplyMonitorTick(object? sender, EventArgs e) =>
        _ = RunWhatsAppAiReplyMonitorTickAsync();

    private async Task RunWhatsAppAiReplyMonitorTickAsync()
    {
        if (!IsWhatsAppAiReplyMonitorEnabled ||
            !IsWhatsAppAiReplySelected ||
            IsWhatsAppFetchRelayEnabled ||
            string.IsNullOrWhiteSpace(_aiReplyMonitorChatName))
        {
            return;
        }

        if (IsAnalyzingWhatsAppConversation ||
            string.IsNullOrWhiteSpace(_aiReplyMonitorLastIncomingKey))
            return;

        if (!await _aiReplyMonitorLock.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (!IsWhatsAppProcessRunning())
            {
                await _dispatcher.InvokeAsync(() =>
                    WhatsAppAiReplyMonitorStatus =
                        $"Monitor paused — WhatsApp not running ('{_aiReplyMonitorChatName}'). Will retry.");
                return;
            }

            await RunWhatsAppIntelligenceWithPollingPausedAsync(async () =>
                await AnalyzeWhatsAppConversationCoreAsync(
                    _aiReplyMonitorChatName,
                    respectAwaitingSender: true,
                    aiMonitorPoll: true).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ClearAiReplyMonitorInFlightIncoming();
            _logger.LogWarning(ex, "AI reply monitor tick failed for {ChatName}", _aiReplyMonitorChatName);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppAiReplyMonitorStatus =
                    $"Monitor error for '{_aiReplyMonitorChatName}' — {ex.Message}. Will retry in 10s.");
        }
        finally
        {
            _aiReplyMonitorLock.Release();
        }
    }

    private async Task SetAiReplyMonitorQuietStatusAsync(string message)
    {
        await _dispatcher.InvokeAsync(() => WhatsAppAiReplyMonitorStatus = message);
    }
}
