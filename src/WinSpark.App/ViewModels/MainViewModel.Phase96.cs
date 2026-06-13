using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string _pendingVerificationMessage = string.Empty;
    [ObservableProperty] private string _pendingVerificationChat = string.Empty;
    [ObservableProperty] private string _pendingVerificationSendTime = string.Empty;
    [ObservableProperty] private string _strategyReliabilitySummary = string.Empty;
    [ObservableProperty] private string _phase96CompletionStatus = string.Empty;
    [ObservableProperty] private string _manualVerificationAssistStatus = "Run harness with send enabled to use manual verification assist.";

    private void InitializePhase96()
    {
    }

    private void UpdatePendingVerificationFromTrace()
    {
        PendingVerificationMessage = WhatsAppOperationTrace.Instance.LastInsertedText ?? string.Empty;
        PendingVerificationChat = WhatsAppOperationTrace.Instance.BeforeFingerprint?.ChatName ?? string.Empty;
        PendingVerificationSendTime = WhatsAppOperationTrace.Instance.LastSendUtc?.ToLocalTime().ToString("g") ?? "—";
    }

    [RelayCommand]
    private Task SandboxSendMessageAsync() =>
        RunSandboxAsync("Send", () => _whatsAppSandbox.SendInsertedMessageAsync());

    [RelayCommand]
    private Task ConfirmVerificationVisibleAsync() =>
        RunSafeAsync(async () =>
        {
            WhatsAppOperationTrace.Instance.ManualVerificationConfirmed = true;
            var text = WhatsAppOperationTrace.Instance.LastInsertedText ?? PendingVerificationMessage;
            if (string.IsNullOrWhiteSpace(text))
            {
                await _dispatcher.InvokeAsync(() => ManualVerificationAssistStatus = "No message to verify.");
                return;
            }
            var result = await _whatsAppSandbox.VerifyMessageAsync(text).ConfigureAwait(false);
            UpdatePendingVerificationFromTrace();
            await _dispatcher.InvokeAsync(() =>
                ManualVerificationAssistStatus = result.Success
                    ? "Manual confirmation accepted — verification passed with operator evidence."
                    : $"Manual confirmation recorded but verification insufficient: {result.Message}");
        }, msg => ManualVerificationAssistStatus = msg, "Confirm verification");

    [RelayCommand]
    private Task RejectVerificationAsync() =>
        RunSafeAsync(async () =>
        {
            WhatsAppOperationTrace.Instance.ManualVerificationConfirmed = false;
            await _dispatcher.InvokeAsync(() =>
                ManualVerificationAssistStatus = "Operator rejected verification — recorded as false negative signal.");
        }, msg => ManualVerificationAssistStatus = msg, "Reject verification");
}
