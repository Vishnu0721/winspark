using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

internal static class ConversationPromptBuilder
{
    public const int MaxMessagesInPrompt = 20;

    public static IReadOnlyList<string> GetLastMessages(IntelligenceConversationContext context)
    {
        if (context.WhatsAppThread.Count > 0)
        {
            return context.WhatsAppThread
                .Where(m => !string.IsNullOrWhiteSpace(m.Text))
                .TakeLast(MaxMessagesInPrompt)
                .Select(m => $"{(m.Sender == MessageSender.Us ? "assistant" : "user")}: {m.Text.Trim()}")
                .ToList();
        }

        var all = new List<string>();
        all.AddRange(context.PreviousMessages);
        if (!string.IsNullOrWhiteSpace(context.LatestMessage))
            all.Add(context.LatestMessage);
        return all.Where(m => !string.IsNullOrWhiteSpace(m)).TakeLast(MaxMessagesInPrompt).ToList();
    }

    public static string FormatMessages(IntelligenceConversationContext context) =>
        string.Join("\n", GetLastMessages(context).Select((m, i) => $"[{i + 1}] {m}"));

    public static string FormatActionItems(IReadOnlyList<ExtractedConversationAction> actions) =>
        actions.Count == 0
            ? "(none)"
            : string.Join("\n", actions.Select(a =>
                $"- {a.ActionType}: {a.Task}" + (string.IsNullOrWhiteSpace(a.Deadline) ? "" : $" (by {a.Deadline})")));

    public static (string System, string User) BuildAnalysisPrompt(
        ConversationAnalysisInput input,
        string memoryPrompt)
    {
        var context = input.Context;
        var messages = FormatMessages(context);
        var actions = FormatActionItems(input.ActionItems);

        var user =
            "Analyze this WhatsApp conversation. Return JSON only with keys: intent, topic, sentiment, priority (Low|Medium|High), actionRequired, confidence, summary.\n\n" +
            $"Chat name: {context.ChatName}\n" +
            $"Conversation summary (context only — analyze full messages below): {context.Summary}\n\n" +
            $"Latest message:\n{context.LatestMessage}\n\n" +
            $"Last {MaxMessagesInPrompt} messages:\n{messages}\n\n" +
            $"Extracted action items:\n{actions}\n" +
            memoryPrompt;

        return ("You analyze messaging conversations using full message history. JSON only. Classify intent specifically (Question, Meeting, Invoice, Task, Greeting, Request, Information). Never suggest sending automatically.", user);
    }

    public static (string System, string User) BuildReplyPrompt(
        ConversationReplyInput input,
        string memoryPrompt,
        string statePrompt,
        IReadOnlyList<string> recentAiReplies,
        int attempt,
        string? rejectionHint)
    {
        var context = input.Context;
        var analysis = input.Analysis;
        var state = input.State;
        var messages = FormatMessages(context);
        var actions = FormatActionItems(input.ActionItems);
        var intent = ConversationIntentHelper.ClassifyIntent(context.LatestMessage, input.ActionItems);
        var guidance = ConversationIntentHelper.IntentReplyGuidance(intent);

        var avoid = recentAiReplies.Count == 0
            ? string.Empty
            : "\nAvoid repeating or closely paraphrasing these previous AI replies:\n" +
              string.Join("\n", recentAiReplies.TakeLast(10).Select(r => $"- {r}"));

        var retry = string.IsNullOrWhiteSpace(rejectionHint)
            ? string.Empty
            : $"\nPrevious attempt rejected: {rejectionHint}. Generate a different, more specific reply.";

        var continuity = string.Empty;
        if (state.Commitments.Any(c => c.Status == "Open"))
        {
            var commitment = state.Commitments.First(c => c.Status == "Open");
            continuity += $"\nIf contact is following up, reference this prior commitment: \"{commitment.Promise}\"";
        }
        if (state.OpenQuestions.Count > 0)
            continuity += $"\nPending contact questions to address: {string.Join("; ", state.OpenQuestions.Select(q => q.Question))}";

        var user =
            "Generate a concise WhatsApp reply draft that continues the conversation naturally. Return JSON only with keys: body, tone (Professional|Casual), confidence, reasoning.\n\n" +
            $"Chat name: {context.ChatName}\n" +
            $"Active topic: {state.ActiveTopic}\n" +
            $"Latest incoming message:\n{context.LatestMessage}\n\n" +
            $"Last {MaxMessagesInPrompt} messages:\n{messages}\n\n" +
            $"Intent: {analysis.Intent} (classified: {intent})\n" +
            $"Topic: {analysis.Topic}\n" +
            $"Priority: {analysis.Priority}\n" +
            $"Action items:\n{actions}\n" +
            memoryPrompt +
            statePrompt +
            avoid +
            retry +
            continuity +
            $"\n\nReply guidance: {guidance}\n" +
            "Rules: Continue the thread — reference prior discussion, open commitments, and pending questions. No generic phrases like 'Thanks for the update' or 'Understood'. Under 280 characters." +
            (attempt > 1 ? $" (attempt {attempt})" : string.Empty);

        return ("You draft multi-turn WhatsApp replies for user review. JSON only. Maintain conversation continuity across messages. Never claim a message was sent.", user);
    }

    public static string FormatStateSnapshot(ConversationStateSnapshot state) =>
        $"Topic: {state.ActiveTopic} | Open questions: {state.OpenQuestions.Count} | Commitments: {state.Commitments.Count(c => c.Status == "Open")} | Risk: {state.Health.RiskLevel}";

    public static ConversationPromptDebugSnapshot BuildDebugSnapshot(
        string analysisSystem,
        string analysisUser,
        string replySystem,
        string replyUser,
        IntelligenceConversationContext context,
        string memorySnapshot,
        IReadOnlyList<ExtractedConversationAction> actions,
        string? stateSnapshot = null)
    {
        var total = analysisSystem.Length + analysisUser.Length + replySystem.Length + replyUser.Length;
        return new ConversationPromptDebugSnapshot
        {
            AnalysisSystemPrompt = analysisSystem,
            AnalysisUserPrompt = analysisUser,
            ReplySystemPrompt = replySystem,
            ReplyUserPrompt = replyUser,
            MessagesSnapshot = FormatMessages(context),
            MemorySnapshot = memorySnapshot,
            ActionItemsSnapshot = FormatActionItems(actions),
            StateSnapshot = stateSnapshot ?? string.Empty,
            TotalPromptChars = total
        };
    }
}
