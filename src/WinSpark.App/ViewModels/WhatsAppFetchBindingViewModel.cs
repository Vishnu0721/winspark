using CommunityToolkit.Mvvm.ComponentModel;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public sealed partial class WhatsAppFetchBindingViewModel : ObservableObject
{
    [ObservableProperty] private string _bindingId = string.Empty;
    [ObservableProperty] private string _groupName = string.Empty;
    [ObservableProperty] private string _fetchUrl = string.Empty;
    [ObservableProperty] private string _apiKey = string.Empty;
    [ObservableProperty] private int _pollIntervalSeconds = FetchWebhookDefaults.DefaultPollIntervalSeconds;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private string _statusLine = "Not polled yet";
    [ObservableProperty] private string _statusIndicator = "#9CA3AF";
    [ObservableProperty] private string _lastPolledDisplay = "—";
    [ObservableProperty] private string _lastSentDisplay = "—";
    [ObservableProperty] private int _totalSent;
    [ObservableProperty] private int _totalPolls;
    [ObservableProperty] private string _localInjectUrl = string.Empty;
    [ObservableProperty] private bool _hasApiKeyConfigured;
    [ObservableProperty] private string _apiKeyStatusLine = "API key: not set";

    partial void OnGroupNameChanged(string value) =>
        LocalInjectUrl = string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : FetchWebhookDefaults.MockInjectUrlForGroup(value);
}