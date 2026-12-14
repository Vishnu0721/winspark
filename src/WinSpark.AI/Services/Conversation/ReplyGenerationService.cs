using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.AI.Services.Conversation;

public sealed class ReplyGenerationService : IReplyGenerationService
{
    private const int MaxAttempts = 3;

    private readonly IConversationMemoryService _memory;
    private readonly IConversationReplyAnalyticsService _analytics;
    private readonly IConversationStateService _stateService;
    private readonly IAiExecutionTraceService _traceService;
    private readonly ICommitmentTracker _commitmentTracker;

    public ReplyGenerationService(
        IConversationMemoryService memory,
        IConversationReplyAnalyticsService analytics,
        IConversationStateService stateService,
        IAiExecutionTraceService traceService,
        ICommitmentTracker commitmentTracker)
    {
        _memory = memory;
        _analytics = analytics;
        _stateService = stateService;
        _traceService = traceService;
        _commitmentTracker = commitmentTracker;
    }

    public (string System, string User) BuildPrompts(ConversationReplyInput input, int attempt, string? rejectionHint)
    {
        const string system =
            "You are texting on WhatsApp as the account owner — a real person receiving messages, not an AI tutor. " +
            "Write ONLY the reply text — casual, natural, and short (one or two sentences), the way a friend would text back. " +
            "Match the sender's tone and energy; use contractions and avoid corporate filler. " +
            "Reply in the same language as the latest incoming message — never switch languages. " +
            "Address the latest incoming message content (the substance you were shown). " +
            "Do NOT translate it, restate it, or continue their lecture / announce their next topic as if you were them. " +
            "Do not add labels.";
        return (system, string.Empty);
    }

    public Task<SuggestedReply> GenerateSandboxReplyAsync(string testMessage, CancellationToken cancellationToken = default)
    {
        var context = new IntelligenceConversationContext
        {
            ChatName = "GptPipelineTest",
            LatestMessage = testMessage.Trim(),
            PreviousMessages = ["Prior thread: billing discussion"],
            Summary = $"GPT pipeline test — latest: {testMessage}",
            Confidence = 1.0
        };

        var analysis = new ConversationAnalysisResult
        {
            Intent = ConversationIntentHelper.ClassifyIntent(testMessage, []),
            Topic = ConversationTopicHelper.DetectTopic(testMessage),
            Sentiment = "Neutral",
            Priority = "Normal",
            Summary = "Sandbox test analysis",
            Confidence = 1.0
        };

        var input = new ConversationReplyInput
        {
            Context = context,
            Analysis = analysis,
            ActionItems = [],
            State = new ConversationStateSnapshot { ChatName = "SandboxTest", ActiveTopic = analysis.Topic }
        };

        return GenerateReplyAsync(input, cancellationToken);
    }

    public async Task<SuggestedReply> GenerateReplyAsync(
        ConversationReplyInput input,
        CancellationToken cancellationToken = default,
        int maxAttempts = MaxAttempts)
    {
        input = NormalizeInput(input);
        var latestMessage = input.Context.LatestMessage;
        maxAttempts = Math.Clamp(maxAttempts, 1, MaxAttempts);

        var memorySnapshot = _memory.BuildHistoryPrompt(input.Context.ChatName);

        if (!HasSufficientContext(input, memorySnapshot))
        {
            var resolved = ResolveBestLatestMessage(input.Context);
            if (!string.IsNullOrWhiteSpace(resolved) && HasMeaningfulMessage(resolved))
            {
                input = WithLatestMessage(input, resolved);
                latestMessage = input.Context.LatestMessage;
            }
            else
            {
                return EnsureNonEmpty(new SuggestedReply
                {
                    Body = string.Empty,
                    Tone = "Professional",
                    Confidence = 0,
                    Reasoning = HasMeaningfulMessage(latestMessage) ? "ContextEmpty" : "LatestMessageEmpty",
                    Source = AiReplySource.Fallback,
                    IsLowQuality = true
                }, latestMessage, ConversationIntentHelper.ClassifyIntent(latestMessage, input.ActionItems));
            }
        }

        var intent = ConversationIntentHelper.ClassifyIntent(latestMessage, input.ActionItems);
        var recentReplies = _memory.GetRecentAiReplies(input.Context.ChatName);
        var history = ConversationPromptBuilder.FormatMessages(input.Context);
        var validation = _traceService.ValidateContext(input.Context, input.State, input.ActionItems, memorySnapshot);

        string? rejectionHint = null;
        AiGptCallRecord? lastCall = null;
        SuggestedReply? lastGptCandidate = null;
        string? lastSystemPrompt = null;
        string? lastUserPrompt = null;
        string? lastRaw = null;
        var gptRequestSent = false;
        var gptResponseReceived = false;

        var openCommitments = _commitmentTracker.GetOpen(input.Context.ChatName);
        var pendingQuestions = input.State.OpenQuestions.Select(q => q.Question).ToList();

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var (system, _) = BuildPrompts(input, attempt, rejectionHint);
            var user = BuildContextualPrompt(latestMessage, input, pendingQuestions, openCommitments, memorySnapshot, rejectionHint);

            lastSystemPrompt = system;
            lastUserPrompt = user;

            var call = await _traceService.ExecuteAsync(new AiConversationGptRequest
            {
                OperationType = AiExecutionOperationType.ReplyGeneration,
                ChatName = input.Context.ChatName,
                SystemPrompt = system,
                UserPrompt = user,
                ConversationHistory = history,
                ChatThread = WhatsAppThreadHelper.ToChatMessages(input.Context.WhatsAppThread),
                MemorySnapshot = memorySnapshot,
                Topic = input.State.ActiveTopic,
                CommitmentsJson = JsonSerializer.Serialize(input.State.Commitments),
                QuestionsJson = JsonSerializer.Serialize(input.State.OpenQuestions),
                ActionItemsJson = JsonSerializer.Serialize(input.ActionItems),
                ContextValidation = validation,
                MaxTokens = 450,
                RetryAttempt = attempt
            }, cancellationToken).ConfigureAwait(false);

            gptRequestSent = true;
            lastCall = call;
            lastRaw = call.RawContent;

            if (call.Success && !string.IsNullOrWhiteSpace(call.RawContent))
                gptResponseReceived = true;

            if (!call.Success)
            {
                rejectionHint = call.FailureReason ?? "GPT call failed";
                continue;
            }

            var candidate = ParseReply(call.Content ?? call.RawContent);
            if (candidate is null)
            {
                rejectionHint = "Could not parse GPT response as reply";
                continue;
            }

            lastGptCandidate = new SuggestedReply
            {
                Body = candidate.Body,
                Tone = candidate.Tone,
                Confidence = candidate.Confidence,
                Reasoning = candidate.Reasoning,
                RawGptResponse = call.RawContent
            };

            var (valid, validationFail) = ValidateReplyBody(candidate.Body, latestMessage);
            if (valid)
            {
                var reply = new SuggestedReply
                {
                    Body = candidate.Body.Trim(),
                    Tone = candidate.Tone,
                    Confidence = candidate.Confidence,
                    Reasoning = string.IsNullOrWhiteSpace(candidate.Reasoning)
                        ? $"GPT reply ({intent})"
                        : candidate.Reasoning,
                    Source = AiReplySource.GPT55,
                    IsLowQuality = false,
                    RawGptResponse = call.RawContent
                };

                await RecordReplyDecisionAsync(
                    input, call, reply, intent, validation, attempt - 1,
                    gptRequestSent, gptResponseReceived, false, null,
                    cancellationToken).ConfigureAwait(false);

                return reply;
            }

            rejectionHint = validationFail ?? "ReplyRejected";
        }

        if (lastGptCandidate is not null)
        {
            var (keptValid, keptReason) = ValidateReplyBody(lastGptCandidate.Body, latestMessage);
            if (keptValid)
            {
            var kept = new SuggestedReply
            {
                Body = lastGptCandidate.Body.Trim(),
                Tone = lastGptCandidate.Tone,
                Confidence = lastGptCandidate.Confidence,
                Reasoning = lastGptCandidate.Reasoning,
                Source = AiReplySource.GPT55,
                IsLowQuality = false,
                RawGptResponse = lastGptCandidate.RawGptResponse ?? lastRaw
            };

            await RecordReplyDecisionAsync(
                input, lastCall, kept, intent, validation, maxAttempts - 1,
                gptRequestSent, gptResponseReceived, false, null,
                cancellationToken).ConfigureAwait(false);

            return kept;
            }
        }

        var failReason = lastCall?.Success == false
            ? "GptRequestFailed"
            : string.IsNullOrWhiteSpace(lastRaw)
                ? "GptResponseEmpty"
                : rejectionHint ?? "ReplyRejected";

        _traceService.RecordFailedReplyGeneration(new FailedReplyGenerationSnapshot
        {
            LatestMessage = latestMessage,
            SystemPrompt = lastSystemPrompt ?? string.Empty,
            UserPrompt = lastUserPrompt ?? string.Empty,
            GptRequestSent = gptRequestSent,
            GptRawResponse = lastRaw,
            QualityResult = rejectionHint,
            PipelineStage = "Rejected",
            FailureReason = failReason,
            FinalReply = string.Empty,
            FinalSource = AiReplySource.Fallback
        });

        var (fallbackReply, fallbackSource, fallbackReason) = BuildFallback(
            input, intent, recentReplies, openCommitments);
        var ensured = EnsureNonEmpty(fallbackReply, latestMessage, intent);
        ensured = new SuggestedReply
        {
            Body = ensured.Body,
            Tone = ensured.Tone,
            Confidence = ensured.Confidence,
            Reasoning = string.IsNullOrWhiteSpace(fallbackReason) ? failReason : fallbackReason,
            Source = fallbackSource,
            IsLowQuality = ensured.IsLowQuality || fallbackSource != AiReplySource.GPT55,
            RawGptResponse = lastRaw
        };

        await RecordReplyDecisionAsync(
            input, lastCall, ensured, intent, validation, MaxAttempts,
            gptRequestSent, gptResponseReceived, ensured.IsLowQuality, failReason,
            cancellationToken, fallbackSource, fallbackReason).ConfigureAwait(false);

        return ensured;
    }

    public static string BuildEmergencyReplyForMessage(string? latestMessage, string? intent = null)
    {
        var resolvedIntent = string.IsNullOrWhiteSpace(intent)
            ? ConversationIntentHelper.ClassifyIntent(latestMessage ?? string.Empty, [])
            : intent;
        return BuildEmergencyReply(latestMessage ?? string.Empty, resolvedIntent);
    }

    public static string ExtractReplyText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Trim();
        if (trimmed.StartsWith("[Local LLM", StringComparison.OrdinalIgnoreCase))
        {
            const string marker = "Processed:";
            var idx = trimmed.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                trimmed = trimmed[(idx + marker.Length)..].Trim();
        }

        var plain = ExtractPlainReply(trimmed);
        return string.IsNullOrWhiteSpace(plain) ? trimmed : plain;
    }

    public static (bool Ok, string FailReason) ValidateReplyBody(string? body, string? userPrompt = null)
    {
        if (body is null)
            return (false, "Empty");

        if (string.IsNullOrWhiteSpace(body))
            return (false, "WhitespaceOnly");

        var trimmed = ExtractReplyText(body);
        if (string.IsNullOrWhiteSpace(trimmed))
            return (false, "WhitespaceOnly");

        if (trimmed.StartsWith("[Local LLM", StringComparison.OrdinalIgnoreCase))
            return (false, "StubProviderEcho");

        if (trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3)
            return (false, "TooShort");

        if (IsPromptStructureEcho(trimmed))
            return (false, "ParserFailed");

        if (!string.IsNullOrWhiteSpace(userPrompt) && IsSameMessage(trimmed, userPrompt))
            return (false, "PromptEcho");

        if (!string.IsNullOrWhiteSpace(userPrompt) && LooksLikeRestatementOrTranslation(trimmed, userPrompt))
            return (false, "PromptEcho");

        if (!string.IsNullOrWhiteSpace(userPrompt) &&
            IsSubstantiveIncoming(userPrompt) &&
            !AddressesLatestIncoming(trimmed, userPrompt))
        {
            return (false, "OffTopicVsLatest");
        }

        if (!string.IsNullOrWhiteSpace(userPrompt) &&
            LooksLikeSkippedTeachingForNextTopic(trimmed, userPrompt))
        {
            return (false, "OffTopicVsLatest");
        }

        if (!string.IsNullOrWhiteSpace(userPrompt) && ReplyLanguageHelper.IsLanguageMismatch(trimmed, userPrompt))
            return (false, "LanguageMismatch");

        return (true, string.Empty);
    }

    /// <summary>
    /// Prepares the latest incoming bubble for the GPT reply prompt.
    /// Must keep the visible substance (head) and any closing question (tail) — never only the last sentence.
    /// </summary>
    internal static string CleanMessageForGpt(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return string.Empty;

        var cleaned = message.Trim();
        cleaned = Regex.Replace(cleaned, @"\b\d{1,2}:\d{2}\s?(am|pm)?\b", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"v'/|v'/", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();

        const int maxChars = 1400;
        if (cleaned.Length <= maxChars)
            return cleaned;

        // Long lecture: keep opening teaching content + closing ask (not last-sentence-only).
        var headLen = Math.Min(900, cleaned.Length);
        var tailLen = Math.Min(400, cleaned.Length - headLen);
        var head = cleaned[..headLen].TrimEnd();
        var tail = cleaned[^tailLen..].TrimStart();
        return head + "\n…\n" + tail;
    }

    private static bool IsSubstantiveIncoming(string incoming) =>
        incoming.Trim().Length >= 80 ||
        incoming.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Length >= 16;

    private static bool AddressesLatestIncoming(string reply, string incoming)
    {
        var keywords = ExtractContentKeywords(incoming);
        if (keywords.Count == 0)
            return true;

        var replyLower = reply.ToLowerInvariant();
        return keywords.Count(k => replyLower.Contains(k, StringComparison.Ordinal)) >= 1;
    }

    /// <summary>
    /// True when incoming taught a topic then offered a later chapter, but the reply only accepts
    /// that next chapter (e.g. heap notes + "Next up: Virtual Memory" → "Sure, let's jump into virtual memory").
    /// </summary>
    private static bool LooksLikeSkippedTeachingForNextTopic(string reply, string incoming)
    {
        var lower = incoming.ToLowerInvariant();
        var offersNext =
            lower.Contains("next up", StringComparison.Ordinal) ||
            lower.Contains("want me to jump", StringComparison.Ordinal) ||
            lower.Contains("shall we move", StringComparison.Ordinal) ||
            Regex.IsMatch(lower, @"concept\s*#?\s*\d+", RegexOptions.CultureInvariant);

        if (!offersNext)
            return false;

        var teachingHits = 0;
        foreach (var marker in new[] { "heap", "vector", "o(log", "o(n)", "interview", "priority", "queue", "insert", "delete", "peek", "sorted", "algorithm" })
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
                teachingHits++;
        }

        if (teachingHits < 2)
            return false;

        var replyLower = reply.ToLowerInvariant();
        var replyTouchesTeaching = new[] { "heap", "vector", "o(log", "o(n)", "interview", "priority", "queue", "insert", "delete", "peek", "sorted" }
            .Any(m => replyLower.Contains(m, StringComparison.Ordinal));
        if (replyTouchesTeaching)
            return false;

        return replyLower.Contains("jump", StringComparison.Ordinal) ||
               replyLower.Contains("virtual", StringComparison.Ordinal) ||
               replyLower.Contains("next", StringComparison.Ordinal) ||
               replyLower.Contains("concept", StringComparison.Ordinal);
    }

    private static bool LooksLikeRestatementOrTranslation(string reply, string incoming)
    {
        var replyNorm = NormalizeForCompare(reply);
        var incomingNorm = NormalizeForCompare(incoming);
        if (replyNorm.Length < 12 || incomingNorm.Length < 12)
            return false;

        if (incomingNorm.Contains(replyNorm, StringComparison.Ordinal) && replyNorm.Length >= incomingNorm.Length * 0.5)
            return true;

        var replyWords = reply.ToLowerInvariant()
            .Split([' ', '\n', '\r', '\t', '?', '!', '.', ',', ';', ':'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4)
            .ToHashSet(StringComparer.Ordinal);
        if (replyWords.Count < 3)
            return false;

        var incomingLower = incoming.ToLowerInvariant();
        var overlap = replyWords.Count(w => incomingLower.Contains(w, StringComparison.Ordinal));
        return overlap >= Math.Max(3, (int)Math.Ceiling(replyWords.Count * 0.7));
    }

    private static List<string> ExtractContentKeywords(string message)
    {
        var stop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "a", "an", "and", "or", "to", "for", "of", "in", "on", "at", "is", "it", "you", "me", "my", "your",
            "can", "could", "would", "please", "this", "that", "with", "from", "are", "was", "be", "do", "did", "have",
            "has", "had", "will", "what", "when", "where", "how", "about", "next", "want", "jump", "into", "concept",
            "sure", "lets", "let", "know", "here", "there", "just", "like", "from", "they", "them", "their"
        };

        return message.ToLowerInvariant()
            .Split([' ', '\n', '\r', '\t', '?', '!', '.', ',', ';', ':', '"', '\'', '(', ')', '[', ']', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4 && !stop.Contains(w))
            .Distinct(StringComparer.Ordinal)
            .Take(12)
            .ToList();
    }

    private static bool IsSameMessage(string reply, string userMessage)
    {
        if (reply.Equals(userMessage.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;

        var a = NormalizeForCompare(reply);
        var b = NormalizeForCompare(userMessage);
        return a.Length > 0 && a == b;
    }

    private static string NormalizeForCompare(string text) =>
        new string(text.Where(c => !char.IsPunctuation(c) && !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

    private static bool PassesMinimalReplyValidation(string? body) =>
        ValidateReplyBody(body).Ok;

    private async Task RecordReplyDecisionAsync(
        ConversationReplyInput input,
        AiGptCallRecord? call,
        SuggestedReply reply,
        string intent,
        AiContextValidationResult validation,
        int retryCount,
        bool gptRequestSent,
        bool gptResponseReceived,
        bool isLowQuality,
        string? failureReason,
        CancellationToken cancellationToken,
        string? sourceOverride = null,
        string? selectionReasonOverride = null)
    {
        var source = sourceOverride ?? reply.Source;
        var rawLen = reply.RawGptResponse?.Length ?? call?.RawContent?.Length ?? 0;
        var reason = selectionReasonOverride ?? BuildGptSelectionReason(input, call, intent);

        await _traceService.RecordDecisionAsync(new AiReplyDecision
        {
            TraceId = call?.TraceId ?? Guid.NewGuid().ToString("N"),
            OperationType = AiExecutionOperationType.ReplyGeneration,
            ReplySource = source,
            FailureReason = source == AiReplySource.GPT55 && !isLowQuality ? null : failureReason,
            SelectionReason = reason,
            ProcessedResponse = reply.Body,
            RawGptResponse = reply.RawGptResponse ?? call?.RawContent,
            ProviderUsed = call?.ProviderUsed,
            ModelUsed = call?.ModelUsed,
            PromptTokens = call?.PromptTokens ?? 0,
            ResponseTokens = call?.ResponseTokens ?? 0,
            DurationMs = call?.DurationMs ?? 0,
            RetryCount = retryCount,
            ContextValidation = validation,
            GptRequestSent = gptRequestSent,
            GptResponseReceived = gptResponseReceived,
            RawResponseLength = rawLen,
            IsLowQuality = isLowQuality
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string ResolveBestLatestMessage(IntelligenceConversationContext context)
    {
        var candidates = context.PreviousMessages
            .Append(context.LatestMessage)
            .Where(m => !string.IsNullOrWhiteSpace(m));
        return WhatsAppOcrQualityHelper.PickLatestChronologicalMessage(candidates);
    }

    private static ConversationReplyInput WithLatestMessage(ConversationReplyInput input, string latestMessage) =>
        new()
        {
            Context = new IntelligenceConversationContext
            {
                ChatName = input.Context.ChatName,
                Participants = input.Context.Participants,
                LatestMessage = latestMessage,
                LatestSender = input.Context.LatestSender,
                LatestTimestamp = input.Context.LatestTimestamp,
                PreviousMessages = input.Context.PreviousMessages,
                Summary = input.Context.Summary,
                Confidence = input.Context.Confidence,
                CapturedAtUtc = input.Context.CapturedAtUtc
            },
            Analysis = input.Analysis,
            ActionItems = input.ActionItems,
            State = input.State
        };

    private static ConversationReplyInput NormalizeInput(ConversationReplyInput input)
    {
        var latest = ResolveLatestMessage(input);
        if (string.Equals(latest, input.Context.LatestMessage, StringComparison.Ordinal))
            return input;

        return new ConversationReplyInput
        {
            Context = new IntelligenceConversationContext
            {
                ChatName = input.Context.ChatName,
                Participants = input.Context.Participants,
                LatestMessage = latest,
                LatestSender = input.Context.LatestSender,
                LatestTimestamp = input.Context.LatestTimestamp,
                PreviousMessages = input.Context.PreviousMessages,
                Summary = input.Context.Summary,
                Confidence = input.Context.Confidence,
                CapturedAtUtc = input.Context.CapturedAtUtc
            },
            Analysis = input.Analysis,
            ActionItems = input.ActionItems,
            State = input.State
        };
    }

    private static bool HasMeaningfulMessage(string? latestMessage)
    {
        if (string.IsNullOrWhiteSpace(latestMessage))
            return false;

        if (latestMessage.Equals("Active topic: General", StringComparison.OrdinalIgnoreCase) ||
            latestMessage.Equals("your message", StringComparison.OrdinalIgnoreCase) ||
            latestMessage.StartsWith("Active topic:", StringComparison.OrdinalIgnoreCase))
            return false;

        return latestMessage.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3;
    }

    private static bool HasSufficientContext(ConversationReplyInput input, string memorySnapshot)
    {
        _ = memorySnapshot;
        return HasMeaningfulMessage(input.Context.LatestMessage);
    }

    private static string ResolveLatestMessage(ConversationReplyInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Context.LatestMessage))
            return input.Context.LatestMessage.Trim();

        var fromQuestion = input.State.OpenQuestions.FirstOrDefault()?.Question;
        if (!string.IsNullOrWhiteSpace(fromQuestion))
            return fromQuestion;

        var fromThread = input.State.PendingTasks.FirstOrDefault()?.Task;
        if (!string.IsNullOrWhiteSpace(fromThread))
            return fromThread;

        return "your message";
    }

    private static string BuildContextualPrompt(
        string latestMessage,
        ConversationReplyInput input,
        List<string> pendingQuestions,
        IReadOnlyList<TrackedCommitment> openCommitments,
        string memorySnapshot,
        string? rejectionHint)
    {
        var sb = new StringBuilder();
        var cleaned = CleanMessageForGpt(latestMessage);

        if (!string.IsNullOrWhiteSpace(input.Context.ChatName) &&
            !input.Context.ChatName.Equals("WhatsApp_Default", StringComparison.OrdinalIgnoreCase))
            sb.AppendLine($"Chat: {input.Context.ChatName}");

        var languageName = ReplyLanguageHelper.GetDisplayName(ReplyLanguageHelper.DetectLanguageCode(cleaned));
        sb.AppendLine($"Latest incoming message:\n\"{cleaned}\"");
        sb.AppendLine($"Reply in {languageName} only. Do not translate or restate it — respond as the recipient in chat.");
        sb.AppendLine("If the message teaches something, react to that content. Do not continue their curriculum or jump to a later topic for them.");

        if (input.Context.WhatsAppThread.Count > 0)
        {
            sb.AppendLine("Prior WhatsApp thread is included for context only (user=contact, assistant=you). Reply to the Latest incoming message above, not to older thread turns.");
        }
        else if (input.Context.PreviousMessages.Count > 0)
        {
            var langCode = ReplyLanguageHelper.DetectLanguageCode(cleaned);
            var sameLang = input.Context.PreviousMessages
                .Where(m => string.Equals(ReplyLanguageHelper.DetectLanguageCode(m), langCode, StringComparison.OrdinalIgnoreCase))
                .TakeLast(5)
                .ToList();
            if (sameLang.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Last messages:");
                foreach (var msg in sameLang)
                    sb.AppendLine($"- {msg}");
            }
        }

        if (!string.IsNullOrWhiteSpace(memorySnapshot))
        {
            sb.AppendLine();
            sb.AppendLine("Conversation history:");
            sb.AppendLine(memorySnapshot);
        }

        if (openCommitments.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Pending commitments:");
            foreach (var c in openCommitments)
                sb.AppendLine($"- {c.Promise}");
        }

        if (pendingQuestions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Open questions:");
            foreach (var q in pendingQuestions)
                sb.AppendLine($"- {q}");
        }

        if (!string.IsNullOrWhiteSpace(rejectionHint))
            sb.AppendLine($"\nPrevious attempt rejected: {rejectionHint}. Be more specific.");

        sb.AppendLine();
        sb.AppendLine("Reply:");
        return sb.ToString();
    }

    private static string BuildGptSelectionReason(ConversationReplyInput input, AiGptCallRecord? call, string intent) =>
        $"Provider: {call?.ModelUsed ?? "n/a"} | Topic: {input.State.ActiveTopic} | Commitments: {input.State.Commitments.Count(c => c.Status == "Open")} | Pending Questions: {input.State.OpenQuestions.Count} | Intent: {intent}";

    private (SuggestedReply Reply, string Source, string Reason) BuildFallback(
        ConversationReplyInput input,
        string intent,
        IReadOnlyList<string> recentReplies,
        IReadOnlyList<TrackedCommitment> trackedCommitments)
    {
        var msg = input.Context.LatestMessage;
        var commitmentReply = TryCommitmentFollowUpReply(input, trackedCommitments);
        if (commitmentReply is not null)
        {
            return (new SuggestedReply
            {
                Body = commitmentReply,
                Tone = "Professional",
                Confidence = 0.6,
                Reasoning = "Template — references existing commitment"
            }, AiReplySource.Template, "Reply references existing commitment from conversation state");
        }

        var body = intent switch
        {
            "Question" => BuildQuestionFallback(msg),
            "Meeting" => BuildMeetingFallback(msg),
            "Invoice" => "I'll send the latest invoice shortly.",
            "Task" => BuildTaskFallback(input.ActionItems, msg),
            "Greeting" => BuildGreetingFallback(msg),
            "Request" => BuildRequestFallback(msg),
            _ => BuildRequestFallback(msg)
        };

        return (new SuggestedReply
        {
            Body = body,
            Tone = "Professional",
            Confidence = 0.55,
            Reasoning = $"Intent-based fallback ({intent})"
        }, AiReplySource.Heuristic, $"Heuristic intent template ({intent}) — GPT unavailable or rejected");
    }

    private static SuggestedReply EnsureNonEmpty(SuggestedReply reply, string latestMessage, string intent)
    {
        if (!string.IsNullOrWhiteSpace(reply.Body))
            return reply;

        return new SuggestedReply
        {
            Body = BuildEmergencyReply(latestMessage, intent),
            Tone = reply.Tone,
            Confidence = 0.25,
            Reasoning = "Emergency reply — all pipeline stages produced empty text",
            Source = AiReplySource.Fallback,
            IsLowQuality = true
        };
    }

    private static string BuildEmergencyReply(string latestMessage, string intent)
    {
        if (string.IsNullOrWhiteSpace(latestMessage) || latestMessage == "your message")
            return "Thanks for your message — I'll get back to you shortly.";

        return intent switch
        {
            "Invoice" => "I'll send the invoice shortly.",
            "Meeting" => "Tomorrow works — what time is best for you?",
            "Greeting" => BuildGreetingFallback(latestMessage),
            "Task" when latestMessage.Contains("report", StringComparison.OrdinalIgnoreCase) =>
                "I'll prepare the report and send it over shortly.",
            _ => $"Thanks for your message about {ExtractSnippet(latestMessage)} — I'll get back to you shortly."
        };
    }

    private static SuggestedReply? ParseReply(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        var trimmed = StripCodeFences(NormalizeGptContent(content.Trim()));
        var root = ConversationGptHelper.TryParseObject(trimmed);
        if (root is not null)
        {
            var el = root.Value;
            var body = el.TryGetProperty("body", out var b) ? b.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(body) && el.TryGetProperty("reply", out var r))
                body = r.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(body) && el.TryGetProperty("message", out var m))
                body = m.GetString() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(body))
            {
                return new SuggestedReply
                {
                    Body = body.Trim(),
                    Tone = el.TryGetProperty("tone", out var t) ? t.GetString() ?? "Professional" : "Professional",
                    Confidence = el.TryGetProperty("confidence", out var c)
                        ? ConversationGptHelper.ReadDouble(c, 0.7)
                        : 0.7,
                    Reasoning = el.TryGetProperty("reasoning", out var re) ? re.GetString() ?? string.Empty : string.Empty
                };
            }
        }

        var plain = ExtractPlainReply(trimmed);
        if (string.IsNullOrWhiteSpace(plain))
            return null;

        if (!plain.StartsWith('{') && !plain.StartsWith('['))
        {
            return new SuggestedReply
            {
                Body = plain,
                Tone = "Professional",
                Confidence = 0.65,
                Reasoning = "Plain-text GPT response"
            };
        }

        return null;
    }

    private static readonly string[] MetadataLinePrefixes =
    [
        "Active topic:", "Topic:", "Intent", "FINAL REPLY:",
        "Reasoning:", "Confidence:", "Tone:", "Body:",
        "Latest incoming message:", "Last messages:", "Conversation history:",
        "Pending commitments:", "Open questions:", "Chat:",
        "Previous attempt rejected:", "[Local LLM"
    ];

    private static bool IsPromptStructureEcho(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("latest incoming message:", StringComparison.Ordinal) ||
               lower.Contains("last messages:", StringComparison.Ordinal) ||
               lower.Contains("conversation history:", StringComparison.Ordinal) ||
               lower.TrimEnd().EndsWith("reply:", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractPlainReply(string content)
    {
        var afterReply = ExtractAfterReplyMarker(content);
        if (!string.IsNullOrWhiteSpace(afterReply))
            return afterReply;

        var lines = content.Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Where(l => !MetadataLinePrefixes.Any(p => l.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .Where(l => !l.TrimStart().StartsWith("Return JSON", StringComparison.OrdinalIgnoreCase))
            .Where(l => !l.Equals("Reply:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var joined = string.Join(' ', lines).Trim().Trim('"');
        return IsPromptStructureEcho(joined) ? string.Empty : joined;
    }

    private static string ExtractAfterReplyMarker(string content)
    {
        const string marker = "Reply:";
        var idx = content.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return string.Empty;

        var after = content[(idx + marker.Length)..].Trim();
        if (string.IsNullOrWhiteSpace(after))
            return string.Empty;

        var lines = after.Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Where(l => !MetadataLinePrefixes.Any(p => l.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var text = string.Join(' ', lines).Trim().Trim('"');
        return IsPromptStructureEcho(text) ? string.Empty : text;
    }

    private static int CountMeaningfulWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static string StripCodeFences(string content)
    {
        if (!content.Contains("```", StringComparison.Ordinal))
            return content;

        var lines = content.Split('\n');
        var filtered = lines.Where(l => !l.TrimStart().StartsWith("```", StringComparison.Ordinal)).ToList();
        return string.Join('\n', filtered).Trim();
    }

    private static string NormalizeGptContent(string content)
    {
        var lines = content.Split('\n')
            .Where(l => !l.TrimStart().StartsWith("[Local LLM", StringComparison.OrdinalIgnoreCase))
            .Where(l => !l.TrimStart().StartsWith("Return JSON", StringComparison.OrdinalIgnoreCase))
            .Where(l => !MetadataLinePrefixes.Any(p => l.TrimStart().StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var joined = string.Join('\n', lines).Trim();
        var jsonStart = joined.IndexOf('{');
        if (jsonStart > 0)
            joined = joined[jsonStart..];

        return joined;
    }

    private string? TryCommitmentFollowUpReply(
        ConversationReplyInput input,
        IReadOnlyList<TrackedCommitment> trackedCommitments)
    {
        if (!_commitmentTracker.IsFollowUp(input.Context.LatestMessage))
            return null;

        TrackedCommitment? open = trackedCommitments.FirstOrDefault();
        if (open is null)
        {
            var stateCommitment = input.State.Commitments.FirstOrDefault(c => c.Status == "Open");
            if (stateCommitment is null)
                return null;
            open = new TrackedCommitment { Promise = stateCommitment.Promise, CreatedAt = stateCommitment.CreatedAtUtc };
        }

        if (open.Promise.Contains("invoice", StringComparison.OrdinalIgnoreCase))
            return "I mentioned earlier that I'll send the invoice. I'm still working on it and will share it shortly.";

        return $"I mentioned earlier that {open.Promise} I'm still working on it and will update you shortly.";
    }

    private static string BuildQuestionFallback(string message)
    {
        var lower = message.ToLowerInvariant();
        if (lower.Contains("when", StringComparison.Ordinal) && lower.Contains("meeting", StringComparison.Ordinal))
            return "The meeting is scheduled for 3 PM — I can confirm the exact time shortly.";
        if (lower.Contains("how much", StringComparison.Ordinal) || lower.Contains("price", StringComparison.Ordinal))
            return "I'll check the amount and get back to you with the exact figure.";
        if (lower.Contains("where", StringComparison.Ordinal))
            return "I'll confirm the location and send you the details shortly.";
        if (lower.Contains("available", StringComparison.Ordinal) || lower.Contains("what time", StringComparison.Ordinal))
            return "I'm available tomorrow afternoon — does 2 PM work for you?";
        return $"Regarding your question — {ExtractSnippet(message)} — I'll confirm and reply shortly.";
    }

    private static string BuildMeetingFallback(string message)
    {
        if (message.Contains("tomorrow", StringComparison.OrdinalIgnoreCase))
            return "Tomorrow works — what time is best for you?";
        return "What time works best for you for the meeting?";
    }

    private static string BuildTaskFallback(IReadOnlyList<ExtractedConversationAction> actions, string message)
    {
        var deadline = actions.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.Deadline))?.Deadline;
        if (!string.IsNullOrWhiteSpace(deadline))
            return $"I'll take care of that and have it ready by {deadline}.";
        if (message.Contains("report", StringComparison.OrdinalIgnoreCase))
            return "I'll prepare the report and send it over shortly.";
        return $"I'll handle {ExtractSnippet(message)} and update you shortly.";
    }

    private static string BuildGreetingFallback(string message)
    {
        var lower = message.ToLowerInvariant();
        if (lower.Contains("how is your day", StringComparison.Ordinal) ||
            lower.Contains("how's your day", StringComparison.Ordinal) ||
            lower.Contains("how are you", StringComparison.Ordinal))
            return "Hi! My day is going well, thank you for asking — how is yours?";
        if (lower.Contains("morning", StringComparison.Ordinal))
            return "Good morning! How can I help you today?";
        if (lower.Contains("afternoon", StringComparison.Ordinal))
            return "Good afternoon! Hope you're doing well.";
        if (lower.Contains("evening", StringComparison.Ordinal))
            return "Good evening! Hope you're doing well.";
        return "Hi! Hope you're doing well — how can I help?";
    }

    private static string BuildRequestFallback(string message)
    {
        if (message.Contains("invoice", StringComparison.OrdinalIgnoreCase))
            return "I'll send the latest invoice shortly.";
        if (message.Contains("meeting", StringComparison.OrdinalIgnoreCase))
            return "What time works best for you for the meeting?";
        if (message.Contains("report", StringComparison.OrdinalIgnoreCase))
            return "I'll prepare the report and send it over shortly.";
        if (message.Contains("available", StringComparison.OrdinalIgnoreCase))
            return "I'm available tomorrow afternoon — does 2 PM work for you?";
        if (message.Contains("start", StringComparison.OrdinalIgnoreCase) &&
            message.Contains("application", StringComparison.OrdinalIgnoreCase))
            return "Sure — I can help you start the application. Which app should I open?";
        if (message.Contains("start", StringComparison.OrdinalIgnoreCase))
            return "Sure — tell me what you'd like to start and I'll help.";
        return $"I'll take care of {ExtractSnippet(message)} and update you shortly.";
    }

    private static string ExtractSnippet(string message)
    {
        var trimmed = message.Trim().TrimEnd('.', '!', '?');
        return trimmed.Length <= 48 ? trimmed.ToLowerInvariant() : trimmed[..48].ToLowerInvariant() + "…";
    }
}
