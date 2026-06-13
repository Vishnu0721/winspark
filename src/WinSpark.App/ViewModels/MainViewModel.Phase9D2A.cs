using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using CommunityToolkit.Mvvm.Input;
using WinSpark.AI.Services.Conversation;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IAiExecutionTraceService _aiTraceService = null!;
    private IReplyGenerationService _replyGenerationService = null!;
    private IGptService _gptService = null!;
    private string _aiDiagnosticsCopyBuffer = string.Empty;

    [ObservableProperty] private string _whatsAppAiDiagnosticsSummary = "Run analysis to view AI diagnostics.";
    [ObservableProperty] private string _whatsAppGptExecutionProof = "GPT Request: — | GPT Response: —";
    [ObservableProperty] private string _whatsAppRawGptReplyText = "(none)";
    [ObservableProperty] private string _whatsAppFinalReplyText = "(none)";
    [ObservableProperty] private string _whatsAppFailedReplySnapshot = string.Empty;
    [ObservableProperty] private string _whatsAppReplySource = "—";
    [ObservableProperty] private string _whatsAppReplyDecisionReason = "—";
    [ObservableProperty] private string _whatsAppAiProvider = "—";
    [ObservableProperty] private string _whatsAppAiModel = "—";
    [ObservableProperty] private string _whatsAppAiPromptTokens = "—";
    [ObservableProperty] private string _whatsAppAiResponseTokens = "—";
    [ObservableProperty] private string _whatsAppAiDuration = "—";
    [ObservableProperty] private string _whatsAppAiFailureReason = "—";
    [ObservableProperty] private string _whatsAppContextValidationSummary = "—";
    [ObservableProperty] private string _whatsAppGptHealthStatus = "Run GPT Validation to check provider health.";
    [ObservableProperty] private bool _showWhatsAppPromptDiagnostics;
    [ObservableProperty] private bool _showWhatsAppRawResponse;
    [ObservableProperty] private string _whatsAppPromptDiagnosticsText = string.Empty;
    [ObservableProperty] private string _whatsAppRawResponseText = string.Empty;

    private void InitializePhase9D2A(
        IAiExecutionTraceService aiTraceService,
        IReplyGenerationService replyGenerationService,
        IGptService gptService)
    {
        _aiTraceService = aiTraceService;
        _replyGenerationService = replyGenerationService;
        _gptService = gptService;
    }

    private void UpdateAiDiagnostics(ConversationAiDiagnostics diagnostics, ConversationPromptDebugSnapshot? promptDebug = null)
    {
        var reply = diagnostics.ReplyDecision;
        WhatsAppReplySource = reply.ReplySource;
        WhatsAppReplyDecisionReason = reply.SelectionReason;
        WhatsAppAiProvider = reply.ProviderUsed ?? "—";
        WhatsAppAiModel = reply.ModelUsed ?? "—";
        WhatsAppAiPromptTokens = reply.PromptTokens.ToString();
        WhatsAppAiResponseTokens = reply.ResponseTokens.ToString();
        WhatsAppAiDuration = $"{reply.DurationMs:F0}ms";
        WhatsAppAiFailureReason = string.IsNullOrWhiteSpace(reply.FailureReason) ? "—" : reply.FailureReason;

        var cv = diagnostics.ContextValidation;
        WhatsAppContextValidationSummary =
            $"History: {cv.HistoryCount} | Topic: {(cv.HasTopic ? "OK" : "WARN")} | Memory: {(cv.HasMemory ? "OK" : "WARN")} | " +
            $"Commitments: {cv.CommitmentCount} | Questions: {cv.QuestionCount} | Actions: {cv.ActionItemCount}" +
            (cv.Warnings.Count > 0 ? $" | Warnings: {string.Join("; ", cv.Warnings)}" : string.Empty);

        WhatsAppGptExecutionProof = BuildGptExecutionProof(reply);
        WhatsAppAiDiagnosticsSummary =
            $"{WhatsAppGptExecutionProof} | Source: {reply.ReplySource} | Provider: {reply.ProviderUsed ?? "n/a"} | Model: {reply.ModelUsed ?? "n/a"} | " +
            $"Tokens: {reply.PromptTokens}/{reply.ResponseTokens} | {reply.DurationMs:F0}ms" +
            (reply.IsLowQuality ? " | LOW QUALITY (displayed anyway)" : string.Empty);

        WhatsAppRawGptReplyText = string.IsNullOrWhiteSpace(reply.RawGptResponse) ? "(none)" : reply.RawGptResponse;
        WhatsAppFinalReplyText = string.IsNullOrWhiteSpace(reply.ProcessedResponse) ? "(none)" : reply.ProcessedResponse;

        var failed = _aiTraceService.LastFailedReplyGeneration;
        WhatsAppFailedReplySnapshot = failed is null
            ? string.Empty
            : $"[{failed.PipelineStage}] {failed.FailureReason}\nPrompt chars: {failed.UserPrompt.Length}\nQuality: {failed.QualityResult ?? "n/a"}\nFinal: {failed.FinalReply}";

        _aiDiagnosticsCopyBuffer = BuildDiagnosticsCopyText(diagnostics, promptDebug);
        WhatsAppPromptDiagnosticsText = BuildPromptDiagnosticsText(diagnostics, promptDebug);
        WhatsAppRawResponseText = BuildRawResponseText(diagnostics);
    }

    [RelayCommand]
    private Task RunGptPipelineTestAsync() =>
        RunSafeAsync(RunGptPipelineTestCoreAsync, msg => WhatsAppIntelligenceStatus = msg, "GPT pipeline test");

    private async Task RunGptPipelineTestCoreAsync()
    {
        const string testMessage = "Can you send the invoice?";
        var trace = new AnalyzePipelineTrace
        {
            Capture = "SKIPPED",
            Parse = "SKIPPED",
            Context = "PASS",
            LatestMessage = testMessage,
            MessageCount = 1,
            HistoryCount = _gptService.Context.MessageCount
        };

        _logger.LogInformation("GPT pipeline test — Capture: SKIPPED | Context: PASS | message={Message}", testMessage);

        var gptResult = await _gptService.GenerateReplyAsync(testMessage).ConfigureAwait(false);

        trace.PromptLength = gptResult.PromptLength;
        trace.RequestSent = gptResult.GptRequestStage == "PASS";
        trace.ResponseLength = gptResult.ResponseLength;
        trace.ResponsePreview = gptResult.ResponsePreview;
        trace.GptRequest = gptResult.GptRequestStage;
        trace.GptResponse = gptResult.GptResponseStage;
        trace.HistoryCount = _gptService.Context.MessageCount;

        var (replyOk, replyFail) = gptResult.Success
            ? ReplyGenerationService.ValidateReplyBody(gptResult.Reply, testMessage)
            : (false, gptResult.FailureReason);
        trace.ReplyValidation = replyOk ? "PASS" : "FAIL";

        if (!gptResult.Success)
            trace.FailureReason = gptResult.FailureReason;
        else if (trace.ReplyValidation == "FAIL")
            trace.FailureReason = replyFail;

        var draftText = replyOk ? gptResult.Reply.Trim() : string.Empty;
        trace.DraftLength = draftText.Length;
        trace.DraftPreview = draftText.Length == 0
            ? string.Empty
            : draftText.Length <= 80 ? draftText : draftText[..80] + "...";

        _logger.LogInformation(
            "GPT pipeline test — {Summary} provider={Provider} model={Model}",
            gptResult.ToSummaryLine(), gptResult.ProviderId, gptResult.Model);

        string? assigned = null;
        if (replyOk)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppLatestMessage = testMessage;
                WhatsAppDraftReplyText = draftText;
                WhatsAppDraftReplyIsReadOnly = false;
                OnPropertyChanged(nameof(WhatsAppDraftReplyText));
                assigned = WhatsAppDraftReplyText;
                WhatsAppGptExecutionProof =
                    $"GPT Request: YES | GPT Response: YES | History: {_gptService.Context.MessageCount} | {gptResult.ResponseLength} chars";
                WhatsAppRawGptReplyText = gptResult.ResponsePreview;
                WhatsAppFinalReplyText = draftText;
                WhatsAppAiProvider = gptResult.ProviderId;
                WhatsAppAiModel = gptResult.Model;
            });

            trace.UiAssignment = string.Equals(assigned, draftText, StringComparison.Ordinal) ? "PASS" : "FAIL";
            if (trace.UiAssignment == "FAIL")
                trace.FailureReason = "UiBindingFailed";
        }
        else
        {
            trace.UiAssignment = "SKIPPED";
            await _dispatcher.InvokeAsync(() =>
            {
                WhatsAppLatestMessage = testMessage;
                WhatsAppDraftReplyText = string.Empty;
                WhatsAppGptExecutionProof = gptResult.ToSummaryLine();
                WhatsAppAiFailureReason = gptResult.FailureReason;
            });
        }

        _logger.LogInformation(
            "GPT pipeline test — UI Assignment: {Ui} draftLen={Len}",
            trace.UiAssignment, trace.DraftLength);

        await ApplyAnalyzePipelineTraceAsync(trace).ConfigureAwait(false);
    }

    [RelayCommand]
    private Task GenerateTestReplyAsync() => RunGptPipelineTestAsync();

    [RelayCommand]
    private Task RunGptValidationAsync() =>
        RunSafeAsync(async () =>
        {
            var result = await _aiTraceService.RunGptValidationAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
                WhatsAppGptHealthStatus = result.Success
                    ? $"GPT OK — Provider: {result.Provider} | Model: {result.Model} | Latency: {result.LatencyMs:F0}ms | Response: {result.RawResponse.Trim()}"
                    : $"GPT FAIL — {result.FailureReason} | Provider: {result.Provider} | Latency: {result.LatencyMs:F0}ms");
        }, msg => WhatsAppGptHealthStatus = msg, "GPT validation");

    [RelayCommand]
    private Task ViewPromptDiagnosticsAsync() =>
        RunSafeAsync(async () =>
        {
            await _dispatcher.InvokeAsync(() =>
            {
                ShowWhatsAppPromptDiagnostics = !ShowWhatsAppPromptDiagnostics;
                if (ShowWhatsAppPromptDiagnostics)
                    ShowWhatsAppRawResponse = false;
            });
        }, _ => { }, "View prompt");

    [RelayCommand]
    private Task ViewRawResponseDiagnosticsAsync() =>
        RunSafeAsync(async () =>
        {
            await _dispatcher.InvokeAsync(() =>
            {
                ShowWhatsAppRawResponse = !ShowWhatsAppRawResponse;
                if (ShowWhatsAppRawResponse)
                    ShowWhatsAppPromptDiagnostics = false;
            });
        }, _ => { }, "View raw response");

    [RelayCommand]
    private Task CopyAiDiagnosticsAsync() =>
        RunSafeAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(_aiDiagnosticsCopyBuffer))
                return;
            await _dispatcher.InvokeAsync(() => Clipboard.SetText(_aiDiagnosticsCopyBuffer));
        }, msg => WhatsAppIntelligenceStatus = msg, "Copy diagnostics");

    private static string BuildPromptDiagnosticsText(ConversationAiDiagnostics diagnostics, ConversationPromptDebugSnapshot? promptDebug)
    {
        var reply = diagnostics.ReplyDecision;
        var analysis = diagnostics.AnalysisDecision;
        var prompts = promptDebug is null ? string.Empty :
            $"\n=== Full prompts sent to GPT ===\n" +
            $"Prompt size: {promptDebug.TotalPromptChars} chars\n\n" +
            $"[Analysis system]\n{promptDebug.AnalysisSystemPrompt}\n\n[user]\n{promptDebug.AnalysisUserPrompt}\n\n" +
            $"[Reply system]\n{promptDebug.ReplySystemPrompt}\n\n[user]\n{promptDebug.ReplyUserPrompt}\n\n" +
            $"Messages:\n{promptDebug.MessagesSnapshot}\n\nMemory:\n{promptDebug.MemorySnapshot}\n\nState:\n{promptDebug.StateSnapshot}";

        return
            $"=== Reply decision ===\n{reply.SelectionReason}\nSource: {reply.ReplySource}\n\n" +
            $"=== Context validation ===\n{FormatValidation(diagnostics.ContextValidation)}\n\n" +
            $"=== Analysis trace ===\nProvider: {analysis?.ProviderUsed} | Model: {analysis?.ModelUsed}\n{analysis?.SelectionReason}\n\n" +
            $"=== Analytics ===\n{diagnostics.Analytics.Summary}" +
            prompts;
    }

    private static string BuildRawResponseText(ConversationAiDiagnostics diagnostics)
    {
        var reply = diagnostics.ReplyDecision;
        return
            $"=== GPT EXECUTION PROOF ===\n{BuildGptExecutionProof(reply)}\n\n" +
            $"=== RAW GPT RESPONSE ===\n{reply.RawGptResponse ?? "(none)"}\n\n" +
            $"=== FINAL REPLY ===\n{reply.ProcessedResponse}\n\n" +
            (reply.RawGptResponse != null && reply.ProcessedResponse != reply.RawGptResponse
                ? "=== Note ===\nRaw was JSON-parsed to extract reply body.\n"
                : string.Empty) +
            $"Failure: {reply.FailureReason ?? "none"}" +
            (reply.IsLowQuality ? "\nQuality: LOW — displayed anyway" : string.Empty);
    }

    private static string BuildGptExecutionProof(AiReplyDecision reply)
    {
        if (!reply.GptRequestSent)
            return $"GPT Request: NO | Reason: {reply.FailureReason ?? "Request not sent"}";

        if (!reply.GptResponseReceived)
            return $"GPT Request: YES | GPT Response: NO | Reason: {reply.FailureReason ?? "Empty response"}";

        return $"GPT Request: YES | GPT Response: YES | Response Length: {reply.RawResponseLength} chars | {reply.DurationMs:F0}ms";
    }

    private static string BuildDiagnosticsCopyText(ConversationAiDiagnostics diagnostics, ConversationPromptDebugSnapshot? promptDebug)
    {
        var reply = diagnostics.ReplyDecision;
        var promptSection = promptDebug is null ? string.Empty : $"\nReply User Prompt:\n{promptDebug.ReplyUserPrompt}";
        return string.Join('\n',
            $"TraceId: {reply.TraceId}",
            $"Reply Source: {reply.ReplySource}",
            $"Provider: {reply.ProviderUsed}",
            $"Model: {reply.ModelUsed}",
            $"Prompt Tokens: {reply.PromptTokens}",
            $"Response Tokens: {reply.ResponseTokens}",
            $"Duration: {reply.DurationMs:F0}ms",
            $"Failure: {reply.FailureReason}",
            $"Reason: {reply.SelectionReason}",
            $"Context: {FormatValidation(diagnostics.ContextValidation)}",
            $"Raw: {reply.RawGptResponse}",
            $"Processed: {reply.ProcessedResponse}",
            promptSection);
    }

    private static string FormatValidation(AiContextValidationResult cv) =>
        $"History={cv.HistoryCount}, Topic={(cv.HasTopic ? "OK" : "MISSING")}, Memory={(cv.HasMemory ? "OK" : "MISSING")}, " +
        $"Commitments={cv.CommitmentCount}, Questions={cv.QuestionCount}, Actions={cv.ActionItemCount}, Valid={cv.IsValid}";
}
