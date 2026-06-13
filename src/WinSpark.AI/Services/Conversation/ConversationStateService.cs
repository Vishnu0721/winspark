using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationStateService : IConversationStateService
{
    private readonly ConcurrentDictionary<string, MutableState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConversationThreadState> _threadStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ICommitmentTracker _commitmentTracker;

    public ConversationStateService(ICommitmentTracker commitmentTracker) =>
        _commitmentTracker = commitmentTracker;

    public ConversationThreadState GetOrCreate(string chatId)
    {
        if (string.IsNullOrWhiteSpace(chatId))
            return new ConversationThreadState();

        return _threadStates.GetOrAdd(chatId, _ => new ConversationThreadState { ChatId = chatId });
    }

    public ConversationThreadState UpdateState(string chatId, IReadOnlyList<WhatsAppMessage> messages)
    {
        if (string.IsNullOrWhiteSpace(chatId))
            return new ConversationThreadState();

        var trimmed = messages.TakeLast(100).ToList();
        var mutable = _states.GetOrAdd(chatId, _ => new MutableState { ChatName = chatId });
        var answered = mutable.AnsweredQuestions.Select(q => q.Question).ToList();

        var openQuestionCount = trimmed
            .Count(m => m.Sender == MessageSender.Contact && m.IsQuestion && !answered.Contains(m.Text, StringComparer.OrdinalIgnoreCase));

        var contactMessages = trimmed.Where(m => m.Sender == MessageSender.Contact).ToList();
        var ourMessages = trimmed.Where(m => m.Sender == MessageSender.Us).ToList();
        var lastContact = contactMessages.LastOrDefault();
        var lastUs = ourMessages.LastOrDefault();
        var responseDelay = lastContact is not null && (lastUs is null || lastUs.Timestamp < lastContact.Timestamp)
            ? (int)(DateTime.Now - lastContact.Timestamp).TotalMinutes
            : 0;

        var openCommitments = _commitmentTracker.GetOpen(chatId);
        var pendingItems = openCommitments.Count;
        var risk = openQuestionCount > 2 || responseDelay > 30 ? "High"
            : pendingItems > 0 || responseDelay > 10 ? "Medium"
            : "Low";

        var thread = new ConversationThreadState
        {
            ChatId = chatId,
            Messages = trimmed,
            LastUpdated = DateTime.Now,
            OpenQuestions = openQuestionCount,
            PendingItems = pendingItems,
            ResponseDelayMinutes = responseDelay,
            RiskLevel = risk,
            ActiveTopic = mutable.ActiveTopic,
            AnsweredQuestions = answered,
            Commitments = openCommitments,
            LatestContactMessage = lastContact?.Text ?? string.Empty
        };

        _threadStates[chatId] = thread;
        mutable.UpdatedAtUtc = DateTime.UtcNow;
        return thread;
    }

    public ConversationThreadState ApplyThreadTopic(string chatId, string topic)
    {
        if (string.IsNullOrWhiteSpace(chatId))
            return new ConversationThreadState();

        var existing = GetOrCreate(chatId);
        var updated = new ConversationThreadState
        {
            ChatId = existing.ChatId,
            Messages = existing.Messages,
            LastUpdated = DateTime.UtcNow,
            OpenQuestions = existing.OpenQuestions,
            PendingItems = existing.PendingItems,
            ResponseDelayMinutes = existing.ResponseDelayMinutes,
            RiskLevel = existing.RiskLevel,
            ActiveTopic = topic,
            AnsweredQuestions = existing.AnsweredQuestions,
            Commitments = existing.Commitments,
            LatestContactMessage = existing.LatestContactMessage
        };
        _threadStates[chatId] = updated;

        if (_states.TryGetValue(chatId, out var mutable))
            mutable.ActiveTopic = topic;

        return updated;
    }

    public ConversationStateSnapshot GetState(string chatName) =>
        string.IsNullOrWhiteSpace(chatName)
            ? new ConversationStateSnapshot()
            : ToSnapshot(_states.GetValueOrDefault(chatName));

    public ConversationStateUpdateResult UpdateState(
        IntelligenceConversationContext context,
        ConversationAnalysisResult analysis,
        IReadOnlyList<ExtractedConversationAction> actions,
        IConversationMemoryService memory)
    {
        if (string.IsNullOrWhiteSpace(context.ChatName))
            return new ConversationStateUpdateResult { State = new ConversationStateSnapshot() };

        var mem = memory.GetMemory(context.ChatName);
        var state = _states.GetOrAdd(context.ChatName, _ => new MutableState { ChatName = context.ChatName });
        var events = new List<(string Stage, string Summary)>();

        var threadMessages = mem?.RecentMessages ?? [];
        var ourReplies = BuildOurReplies(mem);
        var contactMessages = ExtractContactMessages(threadMessages, ourReplies);

        var topic = ConversationTopicHelper.DetectTopicFromMessages(contactMessages.Append(context.LatestMessage));
        if (!string.Equals(state.ActiveTopic, topic, StringComparison.OrdinalIgnoreCase) && topic != "General")
        {
            events.Add(("TopicChanged", $"Topic changed: {state.ActiveTopic} → {topic}"));
            state.TopicHistory.Add(topic);
            state.ActiveTopic = topic;
            memory.RecordTopic(context.ChatName, topic);
        }
        else if (state.ActiveTopic == "General" && topic != "General")
        {
            state.ActiveTopic = topic;
            state.TopicHistory.Add(topic);
            memory.RecordTopic(context.ChatName, topic);
        }

        SyncQuestions(state, contactMessages, ourReplies, events);
        SyncCommitments(state, ourReplies, contactMessages, events);
        SyncTasks(state, actions);

        state.WaitingForUser = state.OpenQuestions.Any(q => q.Status == "Pending") ||
                               state.PendingTasks.Count > 0 ||
                               analysis.ActionRequired;
        state.WaitingForContact = ourReplies.Any(r => r.Contains('?')) &&
                                  !string.IsNullOrWhiteSpace(context.LatestMessage);

        state.LastContactMessageUtc = DateTime.UtcNow;
        state.UpdatedAtUtc = DateTime.UtcNow;

        var baseSnapshot = ToSnapshot(state);
        var health = CalculateHealth(baseSnapshot, context);
        var followUps = BuildFollowUpSuggestions(baseSnapshot, context);

        if (followUps.Count > 0)
            events.Add(("FollowUpSuggested", followUps[0].Title));

        var snapshot = new ConversationStateSnapshot
        {
            ChatName = baseSnapshot.ChatName,
            ActiveTopic = baseSnapshot.ActiveTopic,
            TopicHistory = baseSnapshot.TopicHistory,
            OpenQuestions = baseSnapshot.OpenQuestions,
            AnsweredQuestions = baseSnapshot.AnsweredQuestions,
            Commitments = baseSnapshot.Commitments,
            PendingTasks = baseSnapshot.PendingTasks,
            WaitingForUser = baseSnapshot.WaitingForUser,
            WaitingForContact = baseSnapshot.WaitingForContact,
            Health = health,
            FollowUpSuggestions = followUps,
            UpdatedAtUtc = baseSnapshot.UpdatedAtUtc
        };

        return new ConversationStateUpdateResult
        {
            State = snapshot,
            TimelineEvents = events
        };
    }

    public string BuildStatePrompt(ConversationStateSnapshot state)
    {
        if (string.IsNullOrWhiteSpace(state.ChatName))
            return string.Empty;

        var parts = new List<string>
        {
            $"Active topic: {state.ActiveTopic}",
            $"Waiting for user: {(state.WaitingForUser ? "Yes" : "No")}",
            $"Waiting for contact: {(state.WaitingForContact ? "Yes" : "No")}"
        };

        if (state.OpenQuestions.Count > 0)
            parts.Add("Pending questions from contact:\n" + string.Join("\n", state.OpenQuestions.Select(q => $"- {q.Question}")));

        if (state.Commitments.Any(c => c.Status == "Open"))
            parts.Add("Open commitments (reference these when contact follows up):\n" +
                      string.Join("\n", state.Commitments.Where(c => c.Status == "Open")
                          .Select(c => $"- {c.Promise}" + (string.IsNullOrWhiteSpace(c.Timeframe) ? "" : $" ({c.Timeframe})"))));

        if (state.PendingTasks.Count > 0)
            parts.Add("Pending tasks:\n" + ConversationPromptBuilder.FormatActionItems(state.PendingTasks));

        if (!string.IsNullOrWhiteSpace(state.Health.Summary))
            parts.Add($"Conversation health: {state.Health.Summary}");

        return "\nConversation state:\n" + string.Join("\n", parts);
    }

    private static List<string> BuildOurReplies(ConversationMemoryEntry? mem)
    {
        var replies = new List<string>();
        if (mem is null)
            return replies;

        replies.AddRange(mem.PreviousApprovals);
        if (!string.IsNullOrWhiteSpace(mem.LastSentReply))
            replies.Add(mem.LastSentReply);
        replies.AddRange(mem.AiDrafts);
        return replies.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> ExtractContactMessages(IReadOnlyList<string> threadMessages, IReadOnlyList<string> ourReplies)
    {
        var ours = new HashSet<string>(ourReplies, StringComparer.OrdinalIgnoreCase);
        return threadMessages.Where(m => !ours.Contains(m)).ToList();
    }

    private static void SyncQuestions(
        MutableState state,
        IReadOnlyList<string> contactMessages,
        IReadOnlyList<string> ourReplies,
        List<(string Stage, string Summary)> events)
    {
        var detected = contactMessages
            .Where(IsQuestion)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var question in detected)
        {
            if (state.AllQuestions.Any(q => q.Question.Equals(question, StringComparison.OrdinalIgnoreCase)))
                continue;

            var entry = new MutableQuestion { Question = question, Status = "Pending" };
            state.AllQuestions.Add(entry);
            events.Add(("QuestionDetected", question));
        }

        foreach (var q in state.AllQuestions.Where(q => q.Status == "Pending"))
        {
            if (IsAnswered(q.Question, ourReplies, contactMessages))
            {
                q.Status = "Answered";
                events.Add(("QuestionAnswered", q.Question));
            }
        }

        state.OpenQuestions = state.AllQuestions.Where(q => q.Status == "Pending").ToList();
        state.AnsweredQuestions = state.AllQuestions.Where(q => q.Status == "Answered").ToList();
    }

    private static void SyncCommitments(
        MutableState state,
        IReadOnlyList<string> ourReplies,
        IReadOnlyList<string> contactMessages,
        List<(string Stage, string Summary)> events)
    {
        foreach (var reply in ourReplies)
        {
            if (!LooksLikeCommitment(reply))
                continue;

            if (state.Commitments.Any(c => c.Promise.Equals(reply, StringComparison.OrdinalIgnoreCase)))
                continue;

            state.Commitments.Add(new MutableCommitment
            {
                Promise = reply,
                Timeframe = ExtractTimeframe(reply),
                Status = "Open"
            });
            events.Add(("CommitmentCreated", Truncate(reply, 80)));
        }

        foreach (var commitment in state.Commitments.Where(c => c.Status == "Open"))
        {
            if (contactMessages.Any(m => IsFollowUpOnCommitment(m, commitment.Promise)))
                continue;

            if (contactMessages.Any(m => m.Contains("thanks", StringComparison.OrdinalIgnoreCase) &&
                                         SharesTopic(m, commitment.Promise)))
            {
                commitment.Status = "Completed";
                events.Add(("CommitmentCompleted", Truncate(commitment.Promise, 80)));
            }
        }
    }

    private static void SyncTasks(MutableState state, IReadOnlyList<ExtractedConversationAction> actions) =>
        state.PendingTasks = actions.ToList();

    private static ConversationHealth CalculateHealth(ConversationStateSnapshot state, IntelligenceConversationContext context)
    {
        var pending = state.PendingTasks.Count + state.OpenQuestions.Count +
                      state.Commitments.Count(c => c.Status == "Open");
        var openQuestions = state.OpenQuestions.Count;
        var delay = TimeSpan.FromMinutes(5);

        var risk = pending >= 3 || openQuestions >= 2 ? "High"
            : pending >= 1 || openQuestions >= 1 ? "Medium"
            : "Low";

        return new ConversationHealth
        {
            RiskLevel = risk,
            PendingItems = pending,
            OpenQuestions = openQuestions,
            ResponseDelay = delay,
            Summary = $"Risk {risk} — {pending} pending item(s), {openQuestions} open question(s)"
        };
    }

    private static List<ConversationFollowUpSuggestion> BuildFollowUpSuggestions(
        ConversationStateSnapshot state,
        IntelligenceConversationContext context)
    {
        var list = new List<ConversationFollowUpSuggestion>();
        var msg = context.LatestMessage.ToLowerInvariant();

        if (state.OpenQuestions.Count > 0 && state.WaitingForUser)
        {
            list.Add(new ConversationFollowUpSuggestion
            {
                SuggestionType = "FollowUp",
                Title = "Answer pending questions",
                Description = $"{state.OpenQuestions.Count} question(s) from contact still need a response."
            });
        }

        var openCommitments = state.Commitments.Where(c => c.Status == "Open").ToList();
        if (openCommitments.Count > 0 &&
            (msg.Contains("update", StringComparison.Ordinal) || msg.Contains("any news", StringComparison.Ordinal)))
        {
            list.Add(new ConversationFollowUpSuggestion
            {
                SuggestionType = "Reminder",
                Title = "Reference prior commitment",
                Description = $"Contact is following up — reference: {openCommitments[0].Promise}"
            });
        }

        if (state.Health.PendingItems >= 3)
        {
            list.Add(new ConversationFollowUpSuggestion
            {
                SuggestionType = "Escalation",
                Title = "Multiple pending items",
                Description = "Consider prioritizing or escalating unresolved conversation items."
            });
        }

        if (state.OpenQuestions.Count == 0 && state.PendingTasks.Count == 0 &&
            openCommitments.Count == 0 && msg.Contains("thanks", StringComparison.Ordinal))
        {
            list.Add(new ConversationFollowUpSuggestion
            {
                SuggestionType = "Close",
                Title = "Close conversation",
                Description = "No pending items — a brief closing reply may be appropriate."
            });
        }

        return list;
    }

    private static bool IsQuestion(string message) =>
        message.Contains('?') ||
        message.StartsWith("when ", StringComparison.OrdinalIgnoreCase) ||
        message.StartsWith("can you", StringComparison.OrdinalIgnoreCase) ||
        message.StartsWith("could you", StringComparison.OrdinalIgnoreCase);

    private static bool IsAnswered(string question, IReadOnlyList<string> ourReplies, IReadOnlyList<string> contactMessages)
    {
        var keywords = ExtractKeywords(question);
        if (keywords.Count == 0)
            return ourReplies.Count > 0;

        return ourReplies.Any(reply => keywords.Any(k => reply.Contains(k, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool LooksLikeCommitment(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("i'll", StringComparison.Ordinal) ||
               lower.Contains("i will", StringComparison.Ordinal) ||
               lower.Contains("i'll send", StringComparison.Ordinal) ||
               lower.Contains("i will send", StringComparison.Ordinal) ||
               lower.Contains("take care", StringComparison.Ordinal);
    }

    private static string? ExtractTimeframe(string text)
    {
        var lower = text.ToLowerInvariant();
        if (lower.Contains("today", StringComparison.Ordinal)) return "today";
        if (lower.Contains("tomorrow", StringComparison.Ordinal)) return "tomorrow";
        var match = Regex.Match(lower, @"by\s+(\w+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool IsFollowUpOnCommitment(string message, string commitment)
    {
        var lower = message.ToLowerInvariant();
        return lower.Contains("update", StringComparison.Ordinal) ||
               lower.Contains("any news", StringComparison.Ordinal) ||
               (SharesTopic(message, commitment) && lower.Contains('?'));
    }

    private static bool SharesTopic(string a, string b)
    {
        var keysA = ExtractKeywords(a);
        var keysB = ExtractKeywords(b);
        return keysA.Any(k => keysB.Contains(k, StringComparer.OrdinalIgnoreCase));
    }

    private static List<string> ExtractKeywords(string text) =>
        text.ToLowerInvariant()
            .Split([' ', '\n', '?', '!', '.', ','], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4)
            .Distinct()
            .Take(6)
            .ToList();

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    private static ConversationStateSnapshot ToSnapshot(MutableState? state)
    {
        if (state is null)
            return new ConversationStateSnapshot();

        return new ConversationStateSnapshot
        {
            ChatName = state.ChatName,
            ActiveTopic = state.ActiveTopic,
            TopicHistory = state.TopicHistory.ToList(),
            OpenQuestions = state.OpenQuestions.Select(q => new ConversationQuestion
            {
                Question = q.Question,
                Status = q.Status,
                DetectedAtUtc = q.DetectedAtUtc
            }).ToList(),
            AnsweredQuestions = state.AnsweredQuestions.Select(q => new ConversationQuestion
            {
                Question = q.Question,
                Status = q.Status,
                DetectedAtUtc = q.DetectedAtUtc
            }).ToList(),
            Commitments = state.Commitments.Select(c => new ConversationCommitment
            {
                Promise = c.Promise,
                Timeframe = c.Timeframe,
                Status = c.Status,
                CreatedAtUtc = c.CreatedAtUtc
            }).ToList(),
            PendingTasks = state.PendingTasks.Select(t => new ExtractedConversationAction
            {
                Task = t.Task,
                Deadline = t.Deadline,
                ActionType = t.ActionType,
                Confidence = t.Confidence
            }).ToList(),
            WaitingForUser = state.WaitingForUser,
            WaitingForContact = state.WaitingForContact,
            UpdatedAtUtc = state.UpdatedAtUtc
        };
    }

    private sealed class MutableState
    {
        public string ChatName { get; init; } = string.Empty;
        public string ActiveTopic { get; set; } = "General";
        public List<string> TopicHistory { get; } = [];
        public List<MutableQuestion> AllQuestions { get; } = [];
        public List<MutableQuestion> OpenQuestions { get; set; } = [];
        public List<MutableQuestion> AnsweredQuestions { get; set; } = [];
        public List<MutableCommitment> Commitments { get; } = [];
        public List<ExtractedConversationAction> PendingTasks { get; set; } = [];
        public bool WaitingForUser { get; set; }
        public bool WaitingForContact { get; set; }
        public DateTime LastContactMessageUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    private sealed class MutableQuestion
    {
        public string Question { get; init; } = string.Empty;
        public string Status { get; set; } = "Pending";
        public DateTime DetectedAtUtc { get; init; } = DateTime.UtcNow;
    }

    private sealed class MutableCommitment
    {
        public string Promise { get; init; } = string.Empty;
        public string? Timeframe { get; init; }
        public string Status { get; set; } = "Open";
        public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    }
}
