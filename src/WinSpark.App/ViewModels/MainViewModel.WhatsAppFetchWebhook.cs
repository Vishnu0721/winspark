using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IWhatsAppFetchRelayService _whatsAppFetchRelayService = null!;
    private WhatsAppFetchBindingViewModel? _selectedFetchBinding;
    private bool _isHydratingFetchRelay;
    private bool _suppressRelayToggle;
    private bool _suppressBindingFormSync;
    private bool _preferEmptyChannelForm;
    private CancellationTokenSource? _fetchRefreshDebounce;

    [ObservableProperty] private bool _isWhatsAppFetchRelayEnabled;
    [ObservableProperty] private string _whatsAppFetchRelayStatus =
        "Fetch-Webhook off — configure group bindings to relay GET API messages into WhatsApp automatically.";
    [ObservableProperty] private bool _isLocalMockApiRunning;
    [ObservableProperty] private string _localMockApiHelpText = string.Empty;
    [ObservableProperty] private string _localMockApiStatusText = "Checking…";
    [ObservableProperty] private string _fetchTestGroupName = string.Empty;
    [ObservableProperty] private string _fetchTestMessageText = "hey  i'm winspark testing Fetch-Webhook";
    [ObservableProperty] private string _newFetchGroupName = string.Empty;
    [ObservableProperty] private string _newFetchUrl = string.Empty;
    [ObservableProperty] private string _newFetchApiKey = string.Empty;
    [ObservableProperty] private int _newFetchPollIntervalSeconds = FetchWebhookDefaults.DefaultPollIntervalSeconds;
    [ObservableProperty] private bool _showFetchBindingForm;

    public ObservableCollection<WhatsAppFetchBindingViewModel> WhatsAppFetchBindings { get; } = [];
    public ObservableCollection<WhatsAppFetchMessageViewModel> FetchWebhookMessages { get; } = [];

    public string LocalMockQueueModeHint => "Queues for the chat in the form above — one message per chat.";

    public WhatsAppFetchBindingViewModel? SelectedFetchBinding
    {
        get => _selectedFetchBinding;
        set
        {
            if (!SetProperty(ref _selectedFetchBinding, value))
                return;

            if (value is null || _suppressBindingFormSync || _isHydratingFetchRelay)
                return;

            var formGroup = NewFetchGroupName.Trim();
            if (!string.IsNullOrWhiteSpace(formGroup) &&
                !formGroup.Equals(value.GroupName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            NewFetchGroupName = value.GroupName;
            NewFetchUrl = value.FetchUrl;
            NewFetchPollIntervalSeconds = value.PollIntervalSeconds;
            NewFetchApiKey = string.Empty;
            FetchTestGroupName = value.GroupName;
        }
    }

    private void InitializeWhatsAppFetchWebhook(IWhatsAppFetchRelayService fetchRelayService)
    {
        _whatsAppFetchRelayService = fetchRelayService;
        _whatsAppFetchRelayService.RelayStatusChanged += OnFetchRelayStatusChanged;
        _ = LoadFetchWebhookStateAsync();
    }

    private void OnFetchRelayStatusChanged(object? sender, EventArgs e)
    {
        _fetchRefreshDebounce?.Cancel();
        _fetchRefreshDebounce = new CancellationTokenSource();
        var token = _fetchRefreshDebounce.Token;
        _ = _dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(300, token).ConfigureAwait(true);
                await RefreshFetchRelayStatusAsync().ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Coalesced — a newer status change is pending.
            }
        });
    }

    partial void OnIsWhatsAppFetchRelayEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowWhatsAppManualUnreadPanel));
        if (_isHydratingFetchRelay || _suppressRelayToggle)
            return;

        if (value && !CanEnableFetchRelayToggle())
        {
            _ = _dispatcher.InvokeAsync(() =>
            {
                _suppressRelayToggle = true;
                IsWhatsAppFetchRelayEnabled = false;
                _suppressRelayToggle = false;
                WhatsAppFetchRelayStatus =
                    "Add at least one chat (both ✓ then Add to Chats), then enable monitoring.";
            });
            return;
        }

        _ = ApplyFetchRelayEnabledAsync(value);
    }

    private bool IsCurrentChatBindingSaved() =>
        !string.IsNullOrWhiteSpace(NewFetchGroupName) &&
        WhatsAppFetchBindings.Any(b =>
            b.GroupName.Equals(NewFetchGroupName.Trim(), StringComparison.OrdinalIgnoreCase));

    private async Task LoadFetchWebhookStateAsync()
    {
        var wasEnabled = false;
        try
        {
            _isHydratingFetchRelay = true;
            await _whatsAppFetchRelayService.EnsureRelayInactiveAtStartupAsync().ConfigureAwait(false);
            wasEnabled = await _whatsAppFetchRelayService.GetRelayEnabledAsync().ConfigureAwait(false);
            if (wasEnabled)
                await _whatsAppFetchRelayService.SetRelayEnabledAsync(false).ConfigureAwait(false);

            _suppressRelayToggle = true;
            IsWhatsAppFetchRelayEnabled = false;
            _suppressRelayToggle = false;

            await ReloadFetchBindingsAsync().ConfigureAwait(false);
            await ReloadFetchMessageLogAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load Fetch-Webhook configuration");
        }
        finally
        {
            _isHydratingFetchRelay = false;
            await _dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if (wasEnabled)
                    {
                        WhatsAppFetchRelayStatus =
                            "Previous session had monitoring on — verify chat ✓ and webhook ✓, then enable monitoring.";
                    }

                    if (!string.IsNullOrWhiteSpace(NewFetchUrl))
                        await VerifyWebhookBindingAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Post-load webhook verification failed");
                    WebhookVerifyDetail = $"Auto-verify failed: {ex.Message}";
                }
            });
        }
    }

    private async Task ApplyFetchRelayEnabledAsync(bool enabled)
    {
        try
        {
            if (enabled && IsWhatsAppAutoLoopEnabled)
            {
                IsWhatsAppAutoLoopEnabled = false;
                WhatsAppAutoLoopStatus = "Auto queue paused — Fetch-Webhook relay is active.";
            }

            await _whatsAppFetchRelayService.SetRelayEnabledAsync(enabled).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to toggle Fetch-Webhook relay");
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = $"Fetch-Webhook error: {ex.Message}");
        }
    }

    private async Task ReloadFetchBindingsAsync()
    {
        var selectedId = SelectedFetchBinding?.BindingId;
        var formGroup = NewFetchGroupName.Trim();
        var bindings = await _whatsAppFetchRelayService.GetBindingsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            WhatsAppFetchBindings.Clear();
            foreach (var binding in bindings)
                WhatsAppFetchBindings.Add(ToViewModel(binding));

            WhatsAppFetchBindingViewModel? match = null;
            if (!string.IsNullOrWhiteSpace(formGroup))
            {
                match = WhatsAppFetchBindings.FirstOrDefault(b =>
                    b.GroupName.Equals(formGroup, StringComparison.OrdinalIgnoreCase));
            }
            else if (!string.IsNullOrWhiteSpace(selectedId))
            {
                match = WhatsAppFetchBindings.FirstOrDefault(b => b.BindingId == selectedId);
            }
            else if (!_preferEmptyChannelForm && WhatsAppFetchBindings.Count > 0)
            {
                match = WhatsAppFetchBindings.FirstOrDefault();
            }

            _suppressBindingFormSync = true;
            SelectedFetchBinding = match;
            _suppressBindingFormSync = false;

            if (!string.IsNullOrWhiteSpace(formGroup))
                FetchTestGroupName = formGroup;
            else if (string.IsNullOrWhiteSpace(FetchTestGroupName))
                FetchTestGroupName = match?.GroupName ?? string.Empty;

            NotifyActivityLogFilterUiChanged();
        });
    }

    private async Task ReloadFetchMessageLogAsync()
    {
        var messages = await _whatsAppFetchRelayService.GetRecentMessagesAsync().ConfigureAwait(false);
        var bindings = await _whatsAppFetchRelayService.GetBindingsAsync().ConfigureAwait(false);
        var groupById = bindings.ToDictionary(b => b.BindingId, b => b.GroupName, StringComparer.Ordinal);

        await _dispatcher.InvokeAsync(() =>
        {
            FetchWebhookMessages.Clear();
            foreach (var msg in messages)
            {
                groupById.TryGetValue(msg.BindingId, out var groupName);
                FetchWebhookMessages.Add(new WhatsAppFetchMessageViewModel
                {
                    ReceivedUtc = msg.FetchUtc,
                    GroupName = groupName ?? msg.BindingId,
                    MessagePreview = TruncatePreview(msg.MessageText, 80),
                    Status = FormatMessageStatus(msg.State),
                    AttemptCount = msg.AttemptCount
                });
            }
        });
    }

    private async Task RefreshFetchRelayStatusAsync()
    {
        IsLocalMockApiRunning = _whatsAppFetchRelayService.IsLocalMockRunning;
        LocalMockApiStatusText = IsLocalMockApiRunning
            ? "Listening on http://localhost:5001 (POST inject works while WinSpark is open)"
            : "NOT running — close all WinSpark windows and restart the app";

        var bindings = await _whatsAppFetchRelayService.GetBindingsAsync().ConfigureAwait(false);
        LocalMockApiHelpText = BuildLocalMockApiHelpText(bindings.Count(b => b.IsEnabled));

        if (!IsWhatsAppFetchRelayEnabled)
        {
            WhatsAppFetchRelayStatus =
                "Fetch-Webhook off — enable relay to auto-poll and send. Local mock API still accepts POST injects.";
            await ReloadFetchMessageLogAsync().ConfigureAwait(false);
            return;
        }

        var active = bindings.Count(b => b.IsEnabled);
        var last = bindings
            .Where(b => b.LastFetchUtc.HasValue)
            .OrderByDescending(b => b.LastFetchUtc)
            .FirstOrDefault();

        WhatsAppFetchRelayStatus = active == 0
            ? "Fetch-Webhook on — add at least one enabled group binding."
            : !string.IsNullOrWhiteSpace(_whatsAppFetchRelayService.LastTickHint)
                ? $"Fetch-Webhook on — {_whatsAppFetchRelayService.LastTickHint}"
                : last is null
                    ? $"Fetch-Webhook on — monitoring {active} group binding(s). Polling…"
                    : $"Fetch-Webhook on — {active} binding(s). Last: {last.LastFetchState} for {last.GroupName} at {last.LastFetchUtc!.Value.ToLocalTime():HH:mm:ss}.";

        if (active > 1)
        {
            WhatsAppFetchRelayStatus +=
                " Multiple groups enabled — polls are staggered; pause bindings you are not testing to avoid WhatsApp focus contention.";
        }

        foreach (var vm in WhatsAppFetchBindings)
        {
            var entity = bindings.FirstOrDefault(b => b.BindingId == vm.BindingId);
            if (entity is null)
                continue;

            ApplyBindingEntityToViewModel(vm, entity);

            if (IsLocalMockApiRunning)
            {
                var queued = _whatsAppFetchRelayService.GetMockQueuedCount(vm.GroupName);
                if (queued > 0)
                    vm.StatusLine = $"{queued} message(s) queued — next poll will send one";
            }
        }

        await ReloadFetchMessageLogAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task AddVerifiedChatToChatsAsync()
    {
        if (!CanAddVerifiedChatToChats)
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Verify chat ✓ and webhook ✓, then click Add to Chats.");
            return;
        }

        var saved = await SaveWebhookBindingCoreAsync(triggerPollIfRelayOn: false).ConfigureAwait(false);
        if (saved is null)
            return;

        await _dispatcher.InvokeAsync(() =>
        {
            ApplySavedChannelVerificationState(saved.GroupName);
            WhatsAppFetchRelayStatus =
                $"'{saved.GroupName}' added to Chats — enable Monitoring or add more chats.";
            RecordMonitorActivity(saved.GroupName, "Config", "Chat added to monitoring list");
            NotifyAddToChatsUiChanged();
        });
    }

    [RelayCommand]
    private void AddWhatsAppChannel()
    {
        _preferEmptyChannelForm = true;
        ResetChannelFormForNewEntry();
        WhatsAppFetchRelayStatus =
            "New chat — verify both ✓, then click Add to Chats.";
    }

    [RelayCommand]
    private void SelectWhatsAppChannel(WhatsAppFetchBindingViewModel? channel)
    {
        if (channel is null)
            return;

        _preferEmptyChannelForm = false;
        _suppressBindingFormSync = true;
        SelectedFetchBinding = channel;
        NewFetchGroupName = channel.GroupName;
        NewFetchUrl = channel.FetchUrl;
        NewFetchPollIntervalSeconds = channel.PollIntervalSeconds;
        NewFetchApiKey = string.Empty;
        FetchTestGroupName = channel.GroupName;
        _suppressBindingFormSync = false;

        ApplySavedChannelVerificationState(channel.GroupName);
        NotifyActivityLogFilterUiChanged();
        WhatsAppFetchRelayStatus = channel.IsEnabled
            ? $"Editing '{channel.GroupName}' — monitoring active for this chat."
            : $"Editing '{channel.GroupName}' — chat is paused. Click Resume to poll again.";
    }

    [RelayCommand]
    private void ShowAddFetchBindingForm()
    {
        ShowFetchBindingForm = true;
        NewFetchGroupName = string.Empty;
        NewFetchUrl = FetchWebhookDefaults.MockUrlForGroup("group-name");
        NewFetchPollIntervalSeconds = FetchWebhookDefaults.DefaultPollIntervalSeconds;
        NewFetchApiKey = string.Empty;
        SelectedFetchBinding = null;
    }

    [RelayCommand]
    private void CancelFetchBindingForm()
    {
        ShowFetchBindingForm = false;
        NewFetchGroupName = string.Empty;
        NewFetchUrl = string.Empty;
        NewFetchApiKey = string.Empty;
    }

    [RelayCommand]
    private async Task SaveFetchBindingFormAsync()
    {
        await SaveWebhookBindingCoreAsync().ConfigureAwait(false);
    }

    private async Task<WhatsAppFetchBindingEntity?> SaveWebhookBindingCoreAsync(bool triggerPollIfRelayOn = true)
    {
        if (string.IsNullOrWhiteSpace(NewFetchGroupName) || string.IsNullOrWhiteSpace(NewFetchUrl))
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Enter group name and API URL before saving.");
            return null;
        }

        try
        {
            var groupName = NewFetchGroupName.Trim();
            var pollUrl = FetchWebhookUrlNormalizer.NormalizePollUrl(NewFetchUrl, groupName);
            if (!FetchWebhookUrlNormalizer.TryValidatePollUrl(pollUrl, out var urlError))
            {
                await _dispatcher.InvokeAsync(() => WhatsAppFetchRelayStatus = urlError);
                return null;
            }

            var apiKey = NewFetchApiKey.Trim();
            if (string.IsNullOrEmpty(apiKey))
            {
                var existingByGroup = WhatsAppFetchBindings.FirstOrDefault(b =>
                    b.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase));
                if (existingByGroup is not null)
                    apiKey = existingByGroup.ApiKey.Trim();
                else if (SelectedFetchBinding?.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase) == true)
                    apiKey = SelectedFetchBinding.ApiKey.Trim();
            }

            var bindingId = WhatsAppFetchBindings
                .FirstOrDefault(b => b.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase))
                ?.BindingId;
            if (string.IsNullOrEmpty(bindingId) &&
                SelectedFetchBinding?.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase) == true)
            {
                bindingId = SelectedFetchBinding.BindingId;
            }

            var entity = new WhatsAppFetchBindingEntity
            {
                BindingId = bindingId ?? Guid.NewGuid().ToString("N"),
                GroupName = groupName,
                FetchUrl = pollUrl,
                ApiKey = apiKey,
                PollIntervalSeconds = NewFetchPollIntervalSeconds > 0
                    ? Math.Max(FetchWebhookDefaults.MinPollIntervalSeconds, NewFetchPollIntervalSeconds)
                    : FetchWebhookDefaults.DefaultPollIntervalSeconds,
                IsEnabled = true
            };

            await _whatsAppFetchRelayService.SaveBindingAsync(entity).ConfigureAwait(false);

            var allBindings = await _whatsAppFetchRelayService.GetBindingsAsync().ConfigureAwait(false);
            foreach (var other in allBindings.Where(b =>
                         b.IsEnabled &&
                         !b.BindingId.Equals(entity.BindingId, StringComparison.Ordinal)))
            {
                await _whatsAppFetchRelayService.PauseBindingAsync(other.BindingId).ConfigureAwait(false);
            }

            await _dispatcher.InvokeAsync(() =>
            {
                NewFetchUrl = entity.FetchUrl;
                FetchTestGroupName = entity.GroupName;
                NewFetchApiKey = string.Empty;
                ShowFetchBindingForm = false;
            });
            await ReloadFetchBindingsAsync().ConfigureAwait(false);
            _preferEmptyChannelForm = false;
            NotifyAddToChatsUiChanged();
            if (triggerPollIfRelayOn && IsWhatsAppFetchRelayEnabled)
                await _whatsAppFetchRelayService.PollBindingNowAsync(entity.BindingId).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
            return entity;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Save binding failed");
            await _dispatcher.InvokeAsync(() => WhatsAppFetchRelayStatus = $"Save failed: {ex.Message}");
            return null;
        }
    }

    private async Task PersistVerifiedBindingIfReadyAsync()
    {
        // Chats are added only via Add to Chats — not auto-saved on verify.
        await Task.CompletedTask;
    }

    [RelayCommand]
    private async Task PauseFetchBindingAsync(WhatsAppFetchBindingViewModel? binding)
    {
        if (binding is null || string.IsNullOrWhiteSpace(binding.BindingId))
            return;

        await _whatsAppFetchRelayService.PauseBindingAsync(binding.BindingId).ConfigureAwait(false);
        await ReloadFetchBindingsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
    }

    [RelayCommand]
    private async Task ResumeFetchBindingAsync(WhatsAppFetchBindingViewModel? binding)
    {
        if (binding is null || string.IsNullOrWhiteSpace(binding.BindingId))
            return;

        await _whatsAppFetchRelayService.ResumeBindingAsync(binding.BindingId).ConfigureAwait(false);
        await ReloadFetchBindingsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
    }

    [RelayCommand]
    private async Task PollFetchBindingNowAsync(WhatsAppFetchBindingViewModel? binding)
    {
        if (binding is null || string.IsNullOrWhiteSpace(binding.BindingId))
            return;

        if (!binding.IsEnabled)
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = $"Paused — resume '{binding.GroupName}' to poll and send.");
            return;
        }

        await _whatsAppFetchRelayService.PollBindingNowAsync(binding.BindingId).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
    }

    [RelayCommand]
    private void EditFetchBinding(WhatsAppFetchBindingViewModel? binding)
    {
        if (binding is null)
            return;

        SelectedFetchBinding = binding;
        ShowFetchBindingForm = true;
        NewFetchGroupName = binding.GroupName;
        NewFetchUrl = binding.FetchUrl;
        NewFetchPollIntervalSeconds = binding.PollIntervalSeconds;
        NewFetchApiKey = string.Empty;
    }

    [RelayCommand]
    private async Task ExportFetchBindingsAsync()
    {
        try
        {
            var savePath = await _dispatcher.InvokeAsync(() =>
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "JSON files (*.json)|*.json",
                    FileName = "winspark-fetch-bindings.json",
                    Title = "Export Fetch-Webhook bindings"
                };
                return dialog.ShowDialog() == true ? dialog.FileName : null;
            });

            if (string.IsNullOrWhiteSpace(savePath))
                return;

            var json = await _whatsAppFetchRelayService.ExportBindingsJsonAsync().ConfigureAwait(false);
            await File.WriteAllTextAsync(savePath, json).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = $"Exported bindings to {savePath}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Export bindings failed");
            await _dispatcher.InvokeAsync(() => WhatsAppFetchRelayStatus = $"Export failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ImportFetchBindingsAsync()
    {
        try
        {
            var importPath = await _dispatcher.InvokeAsync(() =>
            {
                var dialog = new OpenFileDialog
                {
                    Filter = "JSON files (*.json)|*.json",
                    Title = "Import Fetch-Webhook bindings"
                };
                return dialog.ShowDialog() == true ? dialog.FileName : null;
            });

            if (string.IsNullOrWhiteSpace(importPath))
                return;

            var json = await File.ReadAllTextAsync(importPath).ConfigureAwait(false);
            var count = await _whatsAppFetchRelayService.ImportBindingsJsonAsync(json).ConfigureAwait(false);
            await ReloadFetchBindingsAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = count > 0
                    ? $"Imported {count} binding(s) from {importPath}"
                    : "No valid bindings found in file.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Import bindings failed");
            await _dispatcher.InvokeAsync(() => WhatsAppFetchRelayStatus = $"Import failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task DeleteFetchBindingAsync(WhatsAppFetchBindingViewModel? binding)
    {
        if (binding is null)
            return;

        if (!string.IsNullOrWhiteSpace(binding.BindingId))
            await _whatsAppFetchRelayService.DeleteBindingAsync(binding.BindingId).ConfigureAwait(false);

        await ReloadFetchBindingsAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
    }

    [RelayCommand]
    private async Task InjectFetchTestMessageAsync()
    {
        var groupName = NewFetchGroupName.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
            groupName = FetchTestGroupName.Trim();

        if (string.IsNullOrWhiteSpace(groupName) || string.IsNullOrWhiteSpace(FetchTestMessageText))
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Select a chat and enter a test message first.");
            return;
        }

        if (IsChatBindingVerified != true || IsWebhookVerified != true)
        {
            await _dispatcher.InvokeAsync(() =>
                WhatsAppFetchRelayStatus = "Verify chat ✓ and webhook ✓ for this chat before queuing a test message.");
            RecordMonitorActivity(groupName, "Test", "Skipped — verify both bindings first");
            return;
        }

        FetchTestGroupName = groupName;
        var messageText = FetchTestMessageText;

        var saved = await SaveWebhookBindingCoreAsync(triggerPollIfRelayOn: false).ConfigureAwait(true);
        if (saved is null)
        {
            RecordMonitorActivity(groupName, "Test", "Skipped — could not save binding for this chat");
            return;
        }

        await _whatsAppFetchRelayService.InjectTestMessageAsync(saved.GroupName, messageText)
            .ConfigureAwait(false);
        RecordMonitorActivity(saved.GroupName, "Test", $"Queued test message ({messageText.Length} chars)");

        await _dispatcher.InvokeAsync(() => FetchTestMessageText = string.Empty);

        RecordMonitorActivity(saved.GroupName, "Poll", "Manual poll after test queue");
        await _whatsAppFetchRelayService.PollBindingNowAsync(saved.BindingId).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
    }

    [RelayCommand]
    private async Task PollFetchWebhookNowAsync()
    {
        try
        {
            if (IsChatBindingVerified != true || IsWebhookVerified != true)
            {
                await _dispatcher.InvokeAsync(() =>
                    WhatsAppFetchRelayStatus = "Verify chat ✓ and webhook ✓ before polling.");
                return;
            }

            var groupName = NewFetchGroupName.Trim();
            if (string.IsNullOrWhiteSpace(groupName) || string.IsNullOrWhiteSpace(NewFetchUrl))
            {
                await _dispatcher.InvokeAsync(() =>
                    WhatsAppFetchRelayStatus = "Enter chat name and webhook URL before polling.");
                return;
            }

            var saved = await SaveWebhookBindingCoreAsync(triggerPollIfRelayOn: false).ConfigureAwait(false);
            if (saved is null)
            {
                RecordMonitorActivity(groupName, "Poll", "Skipped — could not save binding");
                return;
            }

            RecordMonitorActivity(groupName, "Poll", "Manual poll started");
            await _whatsAppFetchRelayService.PollBindingNowAsync(saved.BindingId).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(RefreshFetchRelayStatusAsync);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fetch-Webhook poll now failed");
            await _dispatcher.InvokeAsync(() => WhatsAppFetchRelayStatus = $"Poll failed: {ex.Message}");
        }
    }

    private static void ApplyBindingEntityToViewModel(WhatsAppFetchBindingViewModel vm, WhatsAppFetchBindingEntity entity)
    {
        vm.StatusLine = FormatBindingStatus(entity);
        vm.StatusIndicator = ResolveStatusIndicator(entity);
        vm.LastPolledDisplay = entity.LastFetchUtc?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        vm.LastSentDisplay = entity.LastSendUtc?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        vm.TotalSent = entity.TotalSent;
        vm.TotalPolls = entity.TotalPolls;
        vm.IsEnabled = entity.IsEnabled;
        vm.HasApiKeyConfigured = !string.IsNullOrWhiteSpace(entity.ApiKey);
        vm.ApiKeyStatusLine = vm.HasApiKeyConfigured
            ? "API key: configured (Bearer)"
            : "API key: not set (OK for local mock)";
    }

    private static string ResolveStatusIndicator(WhatsAppFetchBindingEntity binding)
    {
        if (!binding.IsEnabled)
            return "#9CA3AF";

        return binding.LastFetchState switch
        {
            "sending" or "message" => "#3B82F6",
            "error" or "send-failed" => "#EF4444",
            "retrying" => "#F59E0B",
            _ => "#22C55E"
        };
    }

    private static string FormatBindingStatus(WhatsAppFetchBindingEntity binding)
    {
        if (!binding.IsEnabled)
            return "Paused";

        if (binding.LastFetchState == "blank" && !string.IsNullOrWhiteSpace(binding.LastError))
            return binding.LastError;

        if (!string.IsNullOrWhiteSpace(binding.LastError) &&
            binding.LastFetchState is "error" or "send-failed" or "retrying")
            return $"{binding.LastFetchState}: {binding.LastError}";

        if (binding.LastFetchUtc.HasValue)
        {
            if (binding.LastFetchState is "sent-verified" or "sent-unverified" && binding.LastSendUtc.HasValue)
            {
                var verify = binding.LastFetchState == "sent-verified" ? "verified" : "OCR confirmed";
                return $"Sent {binding.LastSendUtc.Value.ToLocalTime():HH:mm:ss} ({verify})";
            }

            return $"Polled {binding.LastFetchUtc.Value.ToLocalTime():HH:mm:ss} — {binding.LastFetchState}";
        }

        return "Waiting for first poll…";
    }

    private static string FormatMessageStatus(WhatsAppFetchRelayMessageState state) =>
        state switch
        {
            WhatsAppFetchRelayMessageState.Pending => "Read",
            WhatsAppFetchRelayMessageState.Sending => "Sending",
            WhatsAppFetchRelayMessageState.Sent => "Sent",
            WhatsAppFetchRelayMessageState.Failed => "Failed",
            WhatsAppFetchRelayMessageState.Retrying => "Retrying",
            _ => state.ToString()
        };

    private static string TruncatePreview(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Length <= max ? value : value[..max] + "…";
    }

    private static WhatsAppFetchBindingViewModel ToViewModel(WhatsAppFetchBindingEntity binding)
    {
        var vm = new WhatsAppFetchBindingViewModel
        {
            BindingId = binding.BindingId,
            GroupName = binding.GroupName,
            FetchUrl = binding.FetchUrl,
            LocalInjectUrl = FetchWebhookDefaults.MockInjectUrlForGroup(binding.GroupName),
            ApiKey = binding.ApiKey,
            PollIntervalSeconds = binding.PollIntervalSeconds,
            IsEnabled = binding.IsEnabled,
            TotalPolls = binding.TotalPolls,
            TotalSent = binding.TotalSent
        };
        ApplyBindingEntityToViewModel(vm, binding);
        return vm;
    }

    internal bool IsWhatsAppFetchRelayActive() => IsWhatsAppFetchRelayEnabled;

    private static string BuildLocalMockApiHelpText(int enabledBindingCount) =>
        enabledBindingCount switch
        {
            0 => "HOW IT WORKS:\r\n  Add a group binding, then POST test messages to queue them.\r\n",
            1 => "HOW IT WORKS (single group):\r\n" +
                 "  • Poll: GET http://localhost:5001/webhook/YourGroup\r\n" +
                 "  • Inject: POST http://localhost:5001/api/inject  OR  /api/inject/YourGroup\r\n\r\n" +
                 "PowerShell:\r\n" +
                 "  Invoke-RestMethod -Method POST -Uri \"http://localhost:5001/api/inject\" -Body \"hey  i'm winspark testing Fetch-Webhook\"\r\n\r\n" +
                 "Queue empty until you POST — then poll sends automatically.",
            _ => "HOW IT WORKS:\r\n" +
                 "  • Each binding polls GET  →  http://localhost:5001/webhook/YourGroup\r\n" +
                 "  • Shared inject (round-robin in add order):\r\n" +
                 "      POST http://localhost:5001/api/inject       body: msg1  → 1st group\r\n" +
                 "      POST http://localhost:5001/api/inject       body: msg2  → 2nd group\r\n" +
                 "  • Per-group: POST http://localhost:5001/api/inject/YourGroup\r\n\r\n" +
                 "PowerShell — 4 messages alternate groups:\r\n" +
                 "  1..4 | ForEach-Object { Invoke-RestMethod -Method POST -Uri \"http://localhost:5001/api/inject\" -Body \"hey  i'm winspark testing Fetch-Webhook $_\" }\r\n\r\n" +
                 "Queue empty until you POST — then poll sends automatically."
        };
}
