using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.AI;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IConversationIntelligenceCertificationService _conversationCertification = null!;

    [ObservableProperty] private string _whatsAppCertificationScorecard =
        "Phase 9D.3 certification not run yet. Use Analyze Conversation on real WhatsApp chats, then Run Certification.";
    [ObservableProperty] private bool _isRunningConversationCertification;
    [ObservableProperty] private bool _whatsAppCertificationGatePassed;

    private void InitializePhase9D3(IConversationIntelligenceCertificationService certification) =>
        _conversationCertification = certification;

    [RelayCommand]
    private Task RunConversationCertificationAsync() =>
        RunSafeAsync(RunConversationCertificationCoreAsync,
            msg => WhatsAppCertificationScorecard = msg,
            "Conversation certification");

    private async Task RunConversationCertificationCoreAsync()
    {
        await _dispatcher.InvokeAsync(() => IsRunningConversationCertification = true);
        try
        {
            var report = await _conversationCertification.RunFullCertificationAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppCertificationScorecard = report.ScorecardText;
                WhatsAppCertificationGatePassed = report.LivePhaseGatePassed;
                WhatsAppIntelligenceStatus = report.LivePhaseGatePassed
                    ? "Phase 9D.3 certification gate passed on live WhatsApp data."
                    : $"Phase 9D.3 gate not met — {report.GateFailures.Count} issue(s). See scorecard.";
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsRunningConversationCertification = false);
        }
    }
}
