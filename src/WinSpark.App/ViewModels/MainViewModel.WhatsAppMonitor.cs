using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IWhatsAppGroupSender _whatsAppGroupSender = null!;
    private IWhatsAppFetchApiClient _whatsAppFetchApiClient = null!;
    private IWhatsAppMonitorActivityService _whatsAppMonitorActivity = null!;

    [ObservableProperty] private bool? _isChatBindingVerified;
    [ObservableProperty] private bool? _isWebhookVerified;
    [ObservableProperty] private string _chatBindingVerifyDetail = "Not verified yet";
    [ObservableProperty] private string _webhookVerifyDetail = "Not verified yet";
    [ObservableProperty] private bool _isVerifyingChatBinding;
    [ObservableProperty] private bool _isVerifyingWebhook;

    public ObservableCollection<WhatsAppMonitorActivityViewModel> WhatsAppMonitorActivities { get; } = [];

    [ObservableProperty]
    private WhatsAppActivityLogViewMode _activityLogViewMode = WhatsAppActivityLogViewMode.AllChats;

    public bool IsActivityLogAllChats
    {
        get => ActivityLogViewMode == WhatsAppActivityLogViewMode.AllChats;
        set
        {
            if (!value || ActivityLogViewMode == WhatsAppActivityLogViewMode.AllChats)
                return;

            ActivityLogViewMode = WhatsAppActivityLogViewMode.AllChats;
        }
    }

    public bool IsActivityLogSelectedChatOnly
    {
        get => ActivityLogViewMode == WhatsAppActivityLogViewMode.SelectedChatOnly;
        set
        {
            if (!value || ActivityLogViewMode == WhatsAppActivityLogViewMode.SelectedChatOnly)
                return;

            ActivityLogViewMode = WhatsAppActivityLogViewMode.SelectedChatOnly;
        }
    }

    public bool IsActivityLogVerifyAndSendOnly
    {
        get => ActivityLogViewMode == WhatsAppActivityLogViewMode.VerifyAndSendOnly;
        set
        {
            if (!value || ActivityLogViewMode == WhatsAppActivityLogViewMode.VerifyAndSendOnly)
                return;

            ActivityLogViewMode = WhatsAppActivityLogViewMode.VerifyAndSendOnly;
        }
    }

    partial void OnActivityLogViewModeChanged(WhatsAppActivityLogViewMode value)
    {
        OnPropertyChanged(nameof(IsActivityLogAllChats));
        OnPropertyChanged(nameof(IsActivityLogSelectedChatOnly));
        OnPropertyChanged(nameof(IsActivityLogVerifyAndSendOnly));
        ReloadWhatsAppMonitorActivities();
    }

    public string ChatBindingVerifyGlyph => IsChatBindingVerified switch
    {
        true => "✓",
        false => "✗",
        _ => "○"
    };

    public string WebhookVerifyGlyph => IsWebhookVerified switch
    {
        true => "✓",
        false => "✗",
        _ => "○"
    };

    private static readonly Brush VerifyOkBrush = CreateFrozenBrush(0x22, 0xC5, 0x5E);
    private static readonly Brush VerifyFailBrush = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly Brush VerifyPendingBrush = CreateFrozenBrush(0x9C, 0xA3, 0xAF);

    public Brush ChatBindingVerifyBrush => IsChatBindingVerified switch
    {
        true => VerifyOkBrush,
        false => VerifyFailBrush,
        _ => VerifyPendingBrush
    };

    public Brush WebhookVerifyBrush => IsWebhookVerified switch
    {
        true => VerifyOkBrush,
        false => VerifyFailBrush,
        _ => VerifyPendingBrush
    };

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public bool CanStartMonitoring => HasEnabledFetchBindings();

    public bool CanAddVerifiedChatToChats =>
        IsChatBindingVerified == true &&
        IsWebhookVerified == true &&
        !string.IsNullOrWhiteSpace(NewFetchGroupName) &&
        !string.IsNullOrWhiteSpace(NewFetchUrl) &&
        !IsCurrentChatBindingSaved();

    private void NotifyAddToChatsUiChanged() =>
        OnPropertyChanged(nameof(CanAddVerifiedChatToChats));

    internal bool HasEnabledFetchBindings() =>
        WhatsAppFetchBindings.Any(b => b.IsEnabled);

    private bool CanEnableFetchRelayToggle() => HasEnabledFetchBindings();

    private void InitializeWhatsAppMonitor(
        IWhatsAppGroupSender groupSender,
        IWhatsAppFetchApiClient fetchApiClient,
        IWhatsAppMonitorActivityService monitorActivity)
    {
        _whatsAppGroupSender = groupSender;
        _whatsAppFetchApiClient = fetchApiClient;
        _whatsAppMonitorActivity = monitorActivity;
        _whatsAppMonitorActivity.EntryAdded += OnWhatsAppMonitorActivityAdded;
        ReloadWhatsAppMonitorActivities();
    }

    partial void OnIsChatBindingVerifiedChanged(bool? value)
    {
        OnPropertyChanged(nameof(ChatBindingVerifyGlyph));
        OnPropertyChanged(nameof(ChatBindingVerifyBrush));
        OnPropertyChanged(nameof(CanStartMonitoring));
        NotifyAddToChatsUiChanged();
    }

    partial void OnIsWebhookVerifiedChanged(bool? value)
    {
        OnPropertyChanged(nameof(WebhookVerifyGlyph));
        OnPropertyChanged(nameof(WebhookVerifyBrush));
        OnPropertyChanged(nameof(CanStartMonitoring));
        NotifyAddToChatsUiChanged();
    }

    partial void OnNewFetchGroupNameChanged(string value)
    {
        var looksLikeLocal =
            string.IsNullOrWhiteSpace(NewFetchUrl) ||
            NewFetchUrl.Contains("localhost:5001", StringComparison.OrdinalIgnoreCase) ||
            NewFetchUrl.Contains("127.0.0.1:5001", StringComparison.OrdinalIgnoreCase) ||
            NewFetchUrl.Contains("/api/inject", StringComparison.OrdinalIgnoreCase) ||
            NewFetchUrl.StartsWith("POST ", StringComparison.OrdinalIgnoreCase);

        if (looksLikeLocal && !string.IsNullOrWhiteSpace(value))
            NewFetchUrl = FetchWebhookDefaults.MockUrlForGroup(value);

        if (!string.IsNullOrWhiteSpace(value))
            FetchTestGroupName = value.Trim();

        ResetChatBindingVerification();
        ResetWebhookVerification();
        DisableMonitoringUntilReVerified(
            "Chat name changed — verify chat ✓ and webhook ✓, then Add to Chats.");
        OnPropertyChanged(nameof(CanStartMonitoring));
        NotifyAddToChatsUiChanged();
    }

    private void DisableMonitoringUntilReVerified(string statusMessage)
    {
        if (_isHydratingFetchRelay || !IsWhatsAppFetchRelayEnabled)
            return;

        _suppressRelayToggle = true;
        IsWhatsAppFetchRelayEnabled = false;
        _suppressRelayToggle = false;
        WhatsAppFetchRelayStatus = statusMessage;
        _ = ApplyFetchRelayEnabledAsync(false);
    }

    partial void OnNewFetchUrlChanged(string value)
    {
        ResetWebhookVerification();
        OnPropertyChanged(nameof(CanStartMonitoring));
        NotifyAddToChatsUiChanged();
    }

    partial void OnSelectedWhatsAppChatChanged(UnreadChatItemViewModel? value)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.ChatName))
            return;

        NewFetchGroupName = value.ChatName;
        if (IsWhatsAppWebhookAutomationSelected &&
            (string.IsNullOrWhiteSpace(NewFetchUrl) ||
             NewFetchUrl.Contains("localhost:5001", StringComparison.OrdinalIgnoreCase)))
        {
            NewFetchUrl = FetchWebhookDefaults.MockUrlForGroup(value.ChatName);
        }

        if (NewFetchPollIntervalSeconds < FetchWebhookDefaults.MinPollIntervalSeconds)
            NewFetchPollIntervalSeconds = FetchWebhookDefaults.DefaultPollIntervalSeconds;

        ResetChatBindingVerification();
        ResetWebhookVerification();
        ReloadWhatsAppMonitorActivities();
    }

    private void ResetChatBindingVerification()
    {
        IsChatBindingVerified = null;
        ChatBindingVerifyDetail = "Not verified yet";
    }

    private void ResetWebhookVerification()
    {
        IsWebhookVerified = null;
        WebhookVerifyDetail = "Not verified yet";
    }

    [RelayCommand]
    private async Task VerifyChatBindingAsync()
    {
        var chatName = NewFetchGroupName.Trim();
        if (string.IsNullOrWhiteSpace(chatName))
        {
            ChatBindingVerifyDetail = "Enter or select a chat name first.";
            IsChatBindingVerified = false;
            return;
        }

        IsVerifyingChatBinding = true;
        ChatBindingVerifyDetail = $"Opening '{chatName}' in WhatsApp — waiting for search and compose…";
        _whatsAppFetchRelayService.SuspendPolling();
        try
        {
            var trustedX = 0;
            var trustedY = 0;
            if (SelectedWhatsAppChat is not null &&
                string.Equals(SelectedWhatsAppChat.ChatName, chatName, StringComparison.OrdinalIgnoreCase))
            {
                trustedX = SelectedWhatsAppChat.ClickScreenX;
                trustedY = SelectedWhatsAppChat.ClickScreenY;
            }

            var result = await _whatsAppGroupSender
                .ResolveGroupBindingAsync(chatName, trustedX, trustedY)
                .ConfigureAwait(true);
            await _dispatcher.InvokeAsync(() =>
            {
                if (result.Success)
                {
                    IsChatBindingVerified = true;
                    ChatBindingVerifyDetail =
                        $"Compose ready — opened '{result.MatchedChatName}' ({result.Source})";
                    RecordMonitorActivity(chatName, "Verify chat", ChatBindingVerifyDetail);
                }
                else
                {
                    IsChatBindingVerified = false;
                    ChatBindingVerifyDetail = result.FailureReason;
                    RecordMonitorActivity(chatName, "Verify chat", $"Failed — {result.FailureReason}");
                    DisableMonitoringUntilReVerified(
                        "Chat verify failed — fix the binding, verify chat ✓ and webhook ✓, then enable monitoring.");
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Chat binding verification failed for {Chat}", chatName);
            await _dispatcher.InvokeAsync(() =>
            {
                IsChatBindingVerified = false;
                ChatBindingVerifyDetail = ex.Message;
                RecordMonitorActivity(chatName, "Verify chat", $"Error — {ex.Message}");
            });
        }
        finally
        {
            _whatsAppFetchRelayService.ResumePolling();
            await _dispatcher.InvokeAsync(() =>
            {
                IsVerifyingChatBinding = false;
                NotifyAddToChatsUiChanged();
            });
        }
    }

    [RelayCommand]
    private async Task VerifyWebhookBindingAsync()
    {
        var chatName = NewFetchGroupName.Trim();
        var url = NewFetchUrl.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            WebhookVerifyDetail = "Enter a webhook URL first.";
            IsWebhookVerified = false;
            return;
        }

        IsVerifyingWebhook = true;
        WebhookVerifyDetail = "Sending GET request…";
        try
        {
            var pollUrl = Domain.Utilities.FetchWebhookUrlNormalizer.NormalizePollUrl(url, chatName);
            var apiKey = NewFetchApiKey.Trim();
            if (string.IsNullOrEmpty(apiKey))
                apiKey = SelectedFetchBinding?.ApiKey.Trim() ?? string.Empty;

            var probe = await _whatsAppFetchApiClient.ProbeAsync(pollUrl, apiKey, CancellationToken.None)
                .ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                if (probe.Success)
                {
                    IsWebhookVerified = true;
                    WebhookVerifyDetail = probe.Detail;
                    NewFetchUrl = pollUrl;
                    RecordMonitorActivity(chatName, "Verify webhook", probe.Detail);
                }
                else
                {
                    IsWebhookVerified = false;
                    WebhookVerifyDetail = probe.Detail;
                    RecordMonitorActivity(chatName, "Verify webhook", $"Failed — {probe.Detail}");
                    DisableMonitoringUntilReVerified(
                        "Webhook verify failed — fix the URL, verify chat ✓ and webhook ✓, then enable monitoring.");
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Webhook verification failed for {Url}", url);
            await _dispatcher.InvokeAsync(() =>
            {
                IsWebhookVerified = false;
                WebhookVerifyDetail = ex.Message;
                RecordMonitorActivity(chatName, "Verify webhook", $"Error — {ex.Message}");
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() =>
            {
                IsVerifyingWebhook = false;
                NotifyAddToChatsUiChanged();
            });
        }
    }

    private void OnWhatsAppMonitorActivityAdded(object? sender, WhatsAppMonitorActivityEntry entry)
    {
        if (!ShouldShowMonitorActivity(entry))
            return;

        _ = _dispatcher.InvokeAsync(() =>
        {
            WhatsAppMonitorActivities.Insert(0, new WhatsAppMonitorActivityViewModel(entry));
            while (WhatsAppMonitorActivities.Count > 200)
                WhatsAppMonitorActivities.RemoveAt(WhatsAppMonitorActivities.Count - 1);
        });
    }

    private bool ShouldShowMonitorActivity(WhatsAppMonitorActivityEntry entry) =>
        ShouldIncludeInActivityLog(entry);

    private bool ShouldIncludeInActivityLog(WhatsAppMonitorActivityEntry entry)
    {
        if (ActivityLogViewMode == WhatsAppActivityLogViewMode.VerifyAndSendOnly &&
            !WhatsAppMonitorActivityFormatter.IsVerifyOrSendEntry(entry))
        {
            return false;
        }

        if (ActivityLogViewMode != WhatsAppActivityLogViewMode.SelectedChatOnly)
            return true;

        var tracked = NewFetchGroupName.Trim();
        if (string.IsNullOrWhiteSpace(tracked))
            return true;

        return string.IsNullOrWhiteSpace(entry.ChatName) ||
               entry.ChatName.Equals(tracked, StringComparison.OrdinalIgnoreCase);
    }

    private void ReloadWhatsAppMonitorActivities()
    {
        IReadOnlyList<WhatsAppMonitorActivityEntry> entries;
        if (ActivityLogViewMode == WhatsAppActivityLogViewMode.SelectedChatOnly)
        {
            var tracked = NewFetchGroupName.Trim();
            entries = string.IsNullOrWhiteSpace(tracked)
                ? _whatsAppMonitorActivity.GetRecent(count: 100)
                : _whatsAppMonitorActivity.GetRecent(tracked, 100);
        }
        else
        {
            entries = _whatsAppMonitorActivity.GetRecent(count: 100);
        }

        WhatsAppMonitorActivities.Clear();
        foreach (var entry in entries)
        {
            if (ShouldIncludeInActivityLog(entry))
                WhatsAppMonitorActivities.Add(new WhatsAppMonitorActivityViewModel(entry));
        }
    }

    internal void NotifyActivityLogFilterUiChanged()
    {
        OnPropertyChanged(nameof(IsActivityLogAllChats));
        OnPropertyChanged(nameof(IsActivityLogSelectedChatOnly));
        OnPropertyChanged(nameof(IsActivityLogVerifyAndSendOnly));
        ReloadWhatsAppMonitorActivities();
    }

    internal void ApplySavedChannelVerificationState(string groupName)
    {
        IsChatBindingVerified = true;
        IsWebhookVerified = true;
        ChatBindingVerifyDetail = $"Saved chat '{groupName}' — chat binding OK";
        WebhookVerifyDetail = "Webhook saved and previously verified";
        OnPropertyChanged(nameof(CanStartMonitoring));
    }

    internal void ResetChannelFormForNewEntry()
    {
        SelectedFetchBinding = null;
        NewFetchGroupName = string.Empty;
        NewFetchUrl = string.Empty;
        NewFetchApiKey = string.Empty;
        FetchTestGroupName = string.Empty;
        ResetChatBindingVerification();
        ResetWebhookVerification();
        OnPropertyChanged(nameof(CanStartMonitoring));
        NotifyAddToChatsUiChanged();
    }

    internal void RecordMonitorActivity(string chatName, string category, string message)
    {
        _whatsAppMonitorActivity.Record(chatName, category, message);
    }
}
