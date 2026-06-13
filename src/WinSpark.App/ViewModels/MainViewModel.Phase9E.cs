using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;
using CaptureFailureReason = WinSpark.Domain.Models.AI.WhatsAppCaptureFailureReason;
using SendFailureReason = WinSpark.Domain.Models.AI.WhatsAppSendFailureReason;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IWhatsAppConversationPipelineService _whatsAppPipeline = null!;
    private IWhatsAppConversationSessionService _whatsAppSession = null!;
    private IWhatsAppCaptureValidationService _captureValidation = null!;
    private IWhatsAppSendValidationService _sendValidation = null!;

    [ObservableProperty] private string _whatsAppCaptureDebug = "Run Validate Message Capture or Analyze Conversation.";
    [ObservableProperty] private string _whatsAppSessionSummary = "No active session.";
    [ObservableProperty] private string _whatsAppEndToEndStatus = string.Empty;
    [ObservableProperty] private string _whatsAppCaptureTraceText = string.Empty;
    [ObservableProperty] private string _whatsAppCaptureFailureReason = string.Empty;
    [ObservableProperty] private string _whatsAppCaptureImagePath = string.Empty;
    [ObservableProperty] private bool _isRunningWhatsAppEndToEnd;
    [ObservableProperty] private bool _isValidatingMessageCapture;
    [ObservableProperty] private string _whatsAppSendTraceText = string.Empty;
    [ObservableProperty] private string _whatsAppSendFailureReason = string.Empty;
    [ObservableProperty] private bool _isValidatingSendPipeline;

    private void InitializePhase9E(
        IWhatsAppConversationPipelineService pipeline,
        IWhatsAppConversationSessionService session,
        IWhatsAppCaptureValidationService captureValidation,
        IWhatsAppSendValidationService sendValidation)
    {
        _whatsAppPipeline = pipeline;
        _whatsAppSession = session;
        _captureValidation = captureValidation;
        _sendValidation = sendValidation;
    }

    public void ApplySendResult(WhatsAppPipelineSendResult send)
    {
        WhatsAppSendFailureReason = FormatSendFailureReason(send.FailureReason);
        WhatsAppSendTraceText = send.TraceText;
        WhatsAppIntelligenceStatus = WhatsAppOcrQualityHelper.TruncateForDisplay(send.Status, 120);
    }

    private void ApplySessionToCaptureDebug(WhatsAppConversationSession session)
    {
        WhatsAppSessionSummary =
            $"Session: {session.ChatName} | Handle={session.WindowHandle} | PID={session.ProcessId} | " +
            $"Messages={session.MessageCount} | Captured={session.CaptureTimestampUtc.ToLocalTime():HH:mm:ss}";

        WhatsAppExtractionStatus = session.IsCaptured
            ? $"Captured {session.MessageCount} messages via {session.CaptureSource}"
            : $"Capture failed — {session.CaptureFailureReason}";

        WhatsAppCaptureFailureReason = FormatCaptureFailureReason(session.CaptureFailureReason);
        WhatsAppCaptureTraceText = session.CaptureTraceText;
        WhatsAppCaptureImagePath = session.SavedCaptureImagePath ?? string.Empty;

        WhatsAppCaptureDebug = BuildCaptureDebugText(session);
    }

    private void ApplyValidationResult(WhatsAppCaptureValidationResult result)
    {
        WhatsAppCaptureFailureReason = FormatCaptureFailureReason(result.FailureReason);
        WhatsAppCaptureTraceText = result.Trace.ToDisplayText();
        WhatsAppCaptureImagePath = result.Trace.PrimarySavedImagePath ?? string.Empty;

        WhatsAppExtractionStatus = result.Success
            ? $"Validation OK — {result.Messages.Count} messages via {result.Trace.WinningStrategy}"
            : $"Validation failed — {result.FailureReason}";

        WhatsAppCaptureDebug =
            $"{WhatsAppExtractionStatus}\n\n" +
            $"{result.Trace.ToDisplayText()}\n\n" +
            $"── Parsed Messages ──\n{string.Join("\n", result.Trace.ParsedMessages.TakeLast(10))}\n\n" +
            $"── Latest Message ──\n{result.LatestMessage}";
    }

    private static string FormatCaptureFailureReason(CaptureFailureReason reason) =>
        reason == CaptureFailureReason.None ? string.Empty : reason.ToString();

    private static string FormatSendFailureReason(SendFailureReason reason) =>
        reason == SendFailureReason.None ? string.Empty : reason.ToString();

    private static string BuildCaptureDebugText(WhatsAppConversationSession session) =>
        $"Extraction: {(session.IsCaptured ? "SUCCESS" : $"FAILED — {session.CaptureFailureReason}")}\n" +
        $"Chat Header: {session.ChatHeader}\n" +
        $"Compose: {session.ComposeAreaStatus}\n" +
        $"Source: {session.CaptureSource}\n" +
        (string.IsNullOrWhiteSpace(session.SavedCaptureImagePath) ? "" : $"Capture image: {session.SavedCaptureImagePath}\n") +
        "\n" +
        (string.IsNullOrWhiteSpace(session.CaptureTraceText) ? "" : $"── Capture Trace ──\n{session.CaptureTraceText}\n\n") +
        $"── Raw OCR ({session.RawOcrText.Length} chars) ──\n{session.RawOcrText}\n\n" +
        $"── Parsed Messages (last 10) ──\n{session.ParsedMessagesText}\n\n" +
        $"── Latest Message ──\n{session.LatestMessage}";

    [RelayCommand]
    private Task ValidateMessageCaptureAsync() =>
        RunSafeAsync(ValidateMessageCaptureCoreAsync,
            msg => WhatsAppExtractionStatus = msg,
            "Validate message capture");

    private async Task ValidateMessageCaptureCoreAsync()
    {
        await _dispatcher.InvokeAsync(() => IsValidatingMessageCapture = true);
        try
        {
            var session = _whatsAppSession.Current;
            var handle = session?.WindowHandle;
            var result = await _captureValidation.ValidateCaptureAsync(
                handle is > 0 ? handle : null).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                ApplyValidationResult(result);
                WhatsAppLatestMessage = result.LatestMessage;
                WhatsAppIntelligenceStatus = result.StatusMessage;
                CommunicationsStatus = result.StatusMessage;
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsValidatingMessageCapture = false);
        }
    }

    [RelayCommand]
    private Task ValidateSendPipelineAsync() =>
        RunSafeAsync(ValidateSendPipelineCoreAsync,
            msg => WhatsAppIntelligenceStatus = msg,
            "Validate send pipeline");

    private async Task ValidateSendPipelineCoreAsync()
    {
        await _dispatcher.InvokeAsync(() => IsValidatingSendPipeline = true);
        try
        {
            var result = await _sendValidation.ValidateSendPipelineAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppSendFailureReason = FormatSendFailureReason(result.FailureReason);
                WhatsAppSendTraceText = result.Trace.ToDisplayText();
                WhatsAppIntelligenceStatus = WhatsAppOcrQualityHelper.TruncateForDisplay(result.StatusMessage, 120);
                CommunicationsStatus = result.StatusMessage;
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsValidatingSendPipeline = false);
        }
    }

    [RelayCommand]
    private void OpenCaptureFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "winspark", "capture");
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    [RelayCommand]
    private Task RunWhatsAppEndToEndTestAsync() =>
        RunSafeAsync(RunWhatsAppEndToEndTestCoreAsync,
            msg => WhatsAppEndToEndStatus = msg,
            "WhatsApp end-to-end test");

    private async Task RunWhatsAppEndToEndTestCoreAsync()
    {
        await _dispatcher.InvokeAsync(() => IsRunningWhatsAppEndToEnd = true);
        try
        {
            var chatId = GetCurrentWhatsAppChatId();
            var result = await _whatsAppPipeline.RunEndToEndTestAsync(chatId).ConfigureAwait(false);
            var session = _whatsAppSession.Current;
            if (session is not null)
                await _dispatcher.InvokeAsync(() => ApplySessionToCaptureDebug(session));

            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppEndToEndStatus = result.ToStageSummary();
                if (!string.IsNullOrWhiteSpace(result.GeneratedReply))
                    WhatsAppDraftReplyText = result.GeneratedReply;

                WhatsAppSendTraceText = result.TraceText;
                if (result.SendResult is not null)
                    ApplySendResult(result.SendResult);

                WhatsAppIntelligenceStatus = result.AllPass
                    ? $"E2E passed — {result.Status}"
                    : $"E2E incomplete — {result.Status}";
                CommunicationsStatus = WhatsAppEndToEndStatus;
            });
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsRunningWhatsAppEndToEnd = false);
        }
    }
}
