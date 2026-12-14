using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WinSpark.App.ViewModels;



public partial class MainViewModel

{

    [ObservableProperty] private bool _selectedAppIsWhatsApp;

    [ObservableProperty] private bool _showAdvancedPlatformTabs;

    [ObservableProperty] private string _whatsAppUnreadSummaryLine = "Monitoring for unread chats…";

    [ObservableProperty] private string _whatsAppUnreadEmptyHint =

        "Unread chats appear here automatically.\n" +

        "Select a chat to open it in WhatsApp, then review the captured message and suggested reply below.";



    public bool ShowPlatformTabControl => ShowAdvancedPlatformTabs;



    public bool ShowWhatsAppUnreadEmptyState => WhatsAppIncomingChats.Count == 0;



    public bool HasWhatsAppLatestMessage => !string.IsNullOrWhiteSpace(WhatsAppLatestMessagePreview);



    public bool HasWhatsAppDraft => !string.IsNullOrWhiteSpace(WhatsAppDraftReplyText);



    public string WhatsAppLatestMessagePlaceholder =>

        "Latest message appears here when a chat is open in WhatsApp.";



    public string WhatsAppDraftPlaceholder =>

        "Suggested reply appears here after the latest message is captured.";



    public string WhatsAppCommandPanelSubtitle =>

        string.IsNullOrWhiteSpace(WhatsAppChatName) || WhatsAppChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase)

            ? "Open a chat in WhatsApp or pick one from unread list below"

            : $"Active chat: {WhatsAppChatName}";



    public bool ShowWhatsAppManualUnreadPanel => !IsWhatsAppFetchRelayEnabled;

    /// <summary>True = webhook monitor (default). False = AI draft reply. Mutually exclusive UI.</summary>
    [ObservableProperty] private bool _isWhatsAppWebhookAutomationSelected = true;

    public bool IsWhatsAppAiReplySelected => !IsWhatsAppWebhookAutomationSelected;

    public string WhatsAppMonitorIntroText =>
        IsWhatsAppWebhookAutomationSelected
            ? "Pick a chat, verify bindings, then enable monitoring."
            : IsWhatsAppAiAutoSendEnabled
                ? "Pick or type a chat, then Analyze — drafts send automatically. After send, monitor checks every 10s."
                : "Pick or type a chat, then Analyze to draft a reply. Approve & Send when ready; monitor watches after send.";

    partial void OnIsWhatsAppWebhookAutomationSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsWhatsAppAiReplySelected));
        OnPropertyChanged(nameof(WhatsAppMonitorIntroText));
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        if (value)
            StopWhatsAppAiReplyMonitorOnWebhookMode();
    }

    partial void OnSelectedAppIsWhatsAppChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowObservationPanel));
        OnPropertyChanged(nameof(WhatsAppCommandPanelSubtitle));
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(ShowGenericObservationPanel));
    }



    partial void OnShowAdvancedPlatformTabsChanged(bool value)

    {

        OnPropertyChanged(nameof(ShowObservationPanel));

        OnPropertyChanged(nameof(ShowPlatformTabControl));

        OnPropertyChanged(nameof(ShowTechnicalProcessDetailsInUi));

    }



    partial void OnWhatsAppChatNameChanged(string value) =>

        OnPropertyChanged(nameof(WhatsAppCommandPanelSubtitle));



    internal void NotifyWhatsAppUnreadListUiChanged()

    {

        OnPropertyChanged(nameof(ShowWhatsAppUnreadEmptyState));

        OnPropertyChanged(nameof(HasWhatsAppLatestMessage));

        OnPropertyChanged(nameof(HasWhatsAppDraft));

    }



    internal void UpdateWhatsAppSelectionState(string? processName, string? windowTitle = null)
    {
        var title = windowTitle ?? SelectedWindow?.Title;
        var isWhatsApp = IsWhatsAppObservationTarget(processName, title);

        if (isWhatsApp)
        {
            ShowAdvancedPlatformTabs = false;
            if (SelectedWindow is { Handle: > 0 })
            {
                var resolved = _whatsAppSidebarScanner.ResolveWhatsAppHandle(SelectedWindow.Handle);
                if (resolved > 0)
                    _pinnedWhatsAppOperationsHandle = resolved;
            }
        }

        SelectedAppIsWhatsApp = isWhatsApp;
    }



    [RelayCommand]

    private void OpenAdvancedPlatformTabs()

    {

        ShowAdvancedPlatformTabs = true;

        StatusMessage = "Advanced platform tabs — diagnostics, connectors, automation rules, etc.";

    }



    [RelayCommand]

    private void CloseAdvancedPlatformTabs()

    {

        ShowAdvancedPlatformTabs = false;

        StatusMessage = "Observation panel";

    }



    [RelayCommand]

    private void OpenWhatsAppAdvancedTabs() => OpenAdvancedPlatformTabs();



    [RelayCommand]

    private void CloseWhatsAppAdvancedTabs() => CloseAdvancedPlatformTabs();

}


