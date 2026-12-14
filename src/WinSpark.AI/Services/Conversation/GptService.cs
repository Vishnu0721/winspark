using System.Text;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class GptService : IGptService
{
    private readonly IAIGateway _gateway;
    private readonly ILogger<GptService> _logger;

    public GptService(AgentContext context, IAIGateway gateway, ILogger<GptService> logger)
    {
        Context = context;
        _gateway = gateway;
        _logger = logger;
    }

    public AgentContext Context { get; }

    public async Task<GptConversationResult> GenerateReplyAsync(
        string incomingMessage,
        IReadOnlyList<string>? priorMessages = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(incomingMessage))
            return Fail("LatestMessageEmpty", "SKIPPED", "SKIPPED");

        var preloadedThread = Context.GetHistory().ToList();
        var languageCode = ReplyLanguageHelper.DetectLanguageCode(incomingMessage);
        var languageName = ReplyLanguageHelper.GetDisplayName(languageCode);
        var filteredPrior = FilterPriorMessages(priorMessages, incomingMessage, languageCode);

        string? rejectionHint = null;
        ChatCompletionResult? lastResult = null;
        var promptLength = 0;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            Context.Clear();
            if (preloadedThread.Count > 0)
            {
                foreach (var message in preloadedThread)
                {
                    if (message.Role == "assistant")
                        Context.AddAssistantMessage(message.Content);
                    else
                        Context.AddUserMessage(message.Content);
                }
            }
            else
            {
                foreach (var line in filteredPrior)
                    Context.AddUserMessage(line);
            }

            var systemPrompt = BuildSystemPrompt(languageName, attempt > 1, preloadedThread.Count > 0);
            var userPrompt = preloadedThread.Count > 0
                ? BuildThreadReplyInstruction(incomingMessage, languageName, rejectionHint)
                : BuildUserPrompt(incomingMessage, filteredPrior, languageName, rejectionHint);
            Context.AddUserMessage(userPrompt);

            var payload = Context.BuildPayload(maxTokens: 512, temperature: 0.75, systemPromptOverride: systemPrompt);
            promptLength = (payload.SystemPrompt?.Length ?? 0) + payload.Messages.Sum(m => m.Content.Length);

            LogGptPayloadDiagnostics(attempt, languageName, preloadedThread.Count, payload);

            if (!_gateway.IsEnabled)
            {
                _logger.LogWarning("GPT Request skipped — AI gateway is disabled");
                return Fail("GptRequestFailed — AI disabled", "FAIL", "SKIPPED", promptLength);
            }

            var result = await _gateway.CompleteChatAsync(payload, cancellationToken).ConfigureAwait(false);
            lastResult = result;

            if (!result.Success)
            {
                _logger.LogWarning("GPT Request failed — {Error}", result.ErrorMessage);
                return new GptConversationResult
                {
                    Success = false,
                    FailureReason = "GptRequestFailed",
                    GptRequestStage = "FAIL",
                    GptResponseStage = "SKIPPED",
                    PromptLength = promptLength,
                    ProviderId = result.ProviderId,
                    Model = result.Model,
                    ResponsePreview = result.ErrorMessage ?? string.Empty
                };
            }

            var replyText = ReplyGenerationService.ExtractReplyText(result.Content?.Trim());
            if (string.IsNullOrWhiteSpace(replyText))
            {
                rejectionHint = "Empty response";
                continue;
            }

            var (valid, failReason) = ReplyGenerationService.ValidateReplyBody(replyText, incomingMessage);
            if (!valid)
            {
                rejectionHint = failReason;
                _logger.LogWarning("GPT reply rejected — {Reason} preview={Preview}", failReason, Truncate(replyText, 120));
                continue;
            }

            if (ReplyLanguageHelper.IsLanguageMismatch(replyText, incomingMessage))
            {
                rejectionHint = "LanguageMismatch";
                _logger.LogWarning("GPT reply language mismatch — expected {Lang}, preview={Preview}", languageName, Truncate(replyText, 120));
                continue;
            }

            Context.AddAssistantMessage(replyText);

            return new GptConversationResult
            {
                Success = true,
                Reply = replyText,
                GptRequestStage = "PASS",
                GptResponseStage = "PASS",
                PromptLength = promptLength,
                ResponseLength = replyText.Length,
                ResponsePreview = replyText.Length <= 200 ? replyText : replyText[..200],
                ProviderId = result.ProviderId,
                Model = result.Model
            };
        }

        return new GptConversationResult
        {
            Success = false,
            FailureReason = rejectionHint ?? "GptResponseRejected",
            GptRequestStage = "PASS",
            GptResponseStage = "FAIL",
            PromptLength = promptLength,
            ResponseLength = lastResult?.Content?.Length ?? 0,
            ResponsePreview = Truncate(lastResult?.Content, 200),
            ProviderId = lastResult?.ProviderId ?? string.Empty,
            Model = lastResult?.Model ?? string.Empty
        };
    }

    private void LogGptPayloadDiagnostics(int attempt, string languageName, int threadCount, ChatCompletionRequest payload)
    {
        _logger.LogInformation(
            "GPT payload — attempt={Attempt} lang={Lang} threadPreloaded={ThreadCount} messageCount={MessageCount} promptChars={PromptChars}",
            attempt,
            languageName,
            threadCount,
            payload.Messages.Count,
            (payload.SystemPrompt?.Length ?? 0) + payload.Messages.Sum(m => m.Content.Length));

        for (var i = 0; i < payload.Messages.Count; i++)
        {
            var message = payload.Messages[i];
            _logger.LogInformation(
                "GPT payload message[{Index}] role={Role} chars={Chars} preview={Preview}",
                i,
                message.Role,
                message.Content.Length,
                Truncate(message.Content, 100));
        }
    }

    private static string BuildSystemPrompt(string languageName, bool strictRetry, bool hasThread) =>
        strictRetry
            ? AgentContext.DefaultSystemPrompt +
              $"\nRETRY: Previous answer translated, restated, or used the wrong language. Reply ONLY in {languageName}. " +
              "Give a natural conversational reply to the latest message substance — not a translation and not a lecture continuation."
            : AgentContext.DefaultSystemPrompt +
              (hasThread
                  ? $"\nYou are given recent WhatsApp context (user = contact, assistant = you). Reply in {languageName} only to the latest incoming message as the recipient."
                  : $"\nThe latest incoming message is in {languageName}. Reply in {languageName} only — do not translate to English.");

    private static List<string> FilterPriorMessages(
        IReadOnlyList<string>? priorMessages,
        string latestMessage,
        string languageCode)
    {
        if (priorMessages is null || priorMessages.Count == 0)
            return [];

        return priorMessages
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Where(m => !m.Equals(latestMessage.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(m => string.Equals(ReplyLanguageHelper.DetectLanguageCode(m), languageCode, StringComparison.OrdinalIgnoreCase))
            .TakeLast(WhatsAppThreadHelper.DefaultMaxThreadMessages - 1)
            .ToList();
    }

    private static string BuildThreadReplyInstruction(
        string incomingMessage,
        string languageName,
        string? rejectionHint)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Write your next WhatsApp reply in {languageName} only.");
        sb.AppendLine("Prior thread is context only. Reply directly to the latest incoming message below as the recipient.");
        sb.AppendLine("Do NOT translate, restate, or continue their lecture / next topic for them.");
        sb.AppendLine();
        sb.AppendLine($"Latest incoming message to address:\n\"{incomingMessage.Trim()}\"");
        sb.AppendLine();
        sb.Append("Your reply:");

        if (!string.IsNullOrWhiteSpace(rejectionHint))
            sb.AppendLine().Append($"Note: prior attempt rejected ({rejectionHint}). Fix it.");

        return sb.ToString();
    }

    private static string BuildUserPrompt(
        string incomingMessage,
        IReadOnlyList<string> priorMessages,
        string languageName,
        string? rejectionHint)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Write a natural WhatsApp reply in {languageName} only.");
        sb.AppendLine("Do NOT translate or restate the message — respond as the recipient in chat.");
        sb.AppendLine("Address the latest incoming message substance below. Do not continue their lecture.");

        if (priorMessages.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Recent context (same language, oldest first):");
            foreach (var line in priorMessages)
                sb.AppendLine($"- {line}");
        }

        sb.AppendLine();
        sb.AppendLine($"Latest incoming message:\n\"{incomingMessage.Trim()}\"");
        sb.AppendLine();
        sb.Append("Your reply:");

        if (!string.IsNullOrWhiteSpace(rejectionHint))
            sb.AppendLine().Append($"Note: prior attempt rejected ({rejectionHint}). Fix it.");

        return sb.ToString();
    }

    private static GptConversationResult Fail(
        string reason,
        string requestStage,
        string responseStage,
        int promptLength = 0) =>
        new()
        {
            Success = false,
            FailureReason = reason,
            GptRequestStage = requestStage,
            GptResponseStage = responseStage,
            PromptLength = promptLength
        };

    private static string Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : s.Length <= max ? s : s[..max] + "...";
}
