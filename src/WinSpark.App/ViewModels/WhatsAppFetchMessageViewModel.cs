using CommunityToolkit.Mvvm.ComponentModel;

namespace WinSpark.App.ViewModels;

public sealed partial class WhatsAppFetchMessageViewModel : ObservableObject
{
    [ObservableProperty] private DateTime _receivedUtc;
    [ObservableProperty] private string _groupName = string.Empty;
    [ObservableProperty] private string _messagePreview = string.Empty;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private int _attemptCount;
}
