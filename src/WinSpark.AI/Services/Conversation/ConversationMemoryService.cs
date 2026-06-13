using System.Collections.Concurrent;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationMemoryService : IConversationMemoryService
{
    private const int MaxChats = 100;
    private const int MaxMessages = 100;
    private const int MaxAiDrafts = 50;
    private const int MaxApprovals = 20;
    private const int MaxTopics = 20;

    private readonly ConcurrentDictionary<string, MutableMemory> _memory = new(StringComparer.OrdinalIgnoreCase);

    public void RecordContext(IntelligenceConversationContext context, ConversationAnalysisResult? analysis = null)
    {
        if (string.IsNullOrWhiteSpace(context.ChatName))
            return;

        var mem = GetOrCreate(context.ChatName);
        mem.Summary = analysis?.Summary ?? context.Summary;
        mem.UpdatedAtUtc = DateTime.UtcNow;
        TrimChatsIfNeeded();
    }

    public void RecordMessages(IntelligenceConversationContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ChatName))
            return;

        var mem = GetOrCreate(context.ChatName);
        var allMessages = new List<string>();
        allMessages.AddRange(context.PreviousMessages);
        if (!string.IsNullOrWhiteSpace(context.LatestMessage))
            allMessages.Add(context.LatestMessage);

        foreach (var message in allMessages.Where(m => !string.IsNullOrWhiteSpace(m)))
            AppendBounded(mem.RecentMessages, message, MaxMessages);

        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordSuggestion(string chatName, string suggestedReply)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        var mem = GetOrCreate(chatName);
        mem.LastSuggestedReply = suggestedReply;
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordAiReply(string chatName, string aiReply)
    {
        if (string.IsNullOrWhiteSpace(chatName) || string.IsNullOrWhiteSpace(aiReply))
            return;

        var mem = GetOrCreate(chatName);
        AppendBounded(mem.AiDrafts, aiReply, MaxAiDrafts);
        AppendBounded(mem.RecentAiReplies, aiReply, MaxAiDrafts);
        mem.LastSuggestedReply = aiReply;
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordSentReply(string chatName, string sentReply)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        var mem = GetOrCreate(chatName);
        mem.LastSentReply = sentReply;
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordPendingActions(string chatName, IReadOnlyList<ExtractedConversationAction> actions)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        var mem = GetOrCreate(chatName);
        mem.PendingActionItems = actions.ToList();
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordApproval(string chatName, string approvedReply)
    {
        if (string.IsNullOrWhiteSpace(chatName))
            return;

        var mem = GetOrCreate(chatName);
        AppendBounded(mem.PreviousApprovals, approvedReply, MaxApprovals);
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public void RecordTopic(string chatName, string topic)
    {
        if (string.IsNullOrWhiteSpace(chatName) || string.IsNullOrWhiteSpace(topic))
            return;

        var mem = GetOrCreate(chatName);
        if (mem.ActiveTopics.LastOrDefault() != topic)
            AppendBounded(mem.ActiveTopics, topic, MaxTopics);
        mem.UpdatedAtUtc = DateTime.UtcNow;
    }

    public ConversationMemoryEntry? GetMemory(string chatName) =>
        string.IsNullOrWhiteSpace(chatName) ? null : ToEntry(_memory.GetValueOrDefault(chatName));

    public IReadOnlyList<string> GetRecentAiReplies(string chatName) =>
        string.IsNullOrWhiteSpace(chatName) || !_memory.TryGetValue(chatName, out var mem)
            ? []
            : mem.RecentAiReplies.ToList();

    public IReadOnlyList<string> GetThreadMessages(string chatName) =>
        string.IsNullOrWhiteSpace(chatName) || !_memory.TryGetValue(chatName, out var mem)
            ? []
            : mem.RecentMessages.ToList();

    public string BuildHistoryPrompt(string chatName)
    {
        if (string.IsNullOrWhiteSpace(chatName) || !_memory.TryGetValue(chatName, out var mem))
            return string.Empty;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mem.Summary))
            parts.Add($"Prior summary: {mem.Summary}");

        if (mem.RecentMessages.Count > 0)
            parts.Add($"Thread memory ({mem.RecentMessages.Count} messages):\n" +
                      string.Join("\n", mem.RecentMessages.TakeLast(15)));

        if (mem.ActiveTopics.Count > 0)
            parts.Add($"Active discussion topics: {string.Join(" → ", mem.ActiveTopics.TakeLast(5))}");

        if (mem.PendingActionItems.Count > 0)
            parts.Add("Pending action items:\n" + ConversationPromptBuilder.FormatActionItems(mem.PendingActionItems));

        if (mem.AiDrafts.Count > 0)
            parts.Add("Previous AI drafts (do not repeat):\n" +
                      string.Join("\n", mem.AiDrafts.TakeLast(5).Select(r => $"- {r}")));

        if (mem.PreviousApprovals.Count > 0)
            parts.Add("Previous approved replies:\n" +
                      string.Join("\n", mem.PreviousApprovals.TakeLast(5).Select(r => $"- {r}")));

        if (!string.IsNullOrWhiteSpace(mem.LastSentReply))
            parts.Add($"Last sent reply: {mem.LastSentReply}");

        return parts.Count == 0 ? string.Empty : "\nConversation memory:\n" + string.Join("\n", parts);
    }

    public string BuildMemorySnapshot(string chatName)
    {
        var mem = GetMemory(chatName);
        return mem is null ? "(no memory)" : BuildHistoryPrompt(chatName).Trim();
    }

    private MutableMemory GetOrCreate(string chatName) =>
        _memory.GetOrAdd(chatName, _ => new MutableMemory { ChatName = chatName });

    private static void AppendBounded(LinkedList<string> list, string value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (list.Last?.Value == value)
            return;

        list.AddLast(value);
        while (list.Count > max)
            list.RemoveFirst();
    }

    private static ConversationMemoryEntry? ToEntry(MutableMemory? mem) =>
        mem is null ? null : new ConversationMemoryEntry
        {
            ChatName = mem.ChatName,
            Summary = mem.Summary,
            LastSuggestedReply = mem.LastSuggestedReply,
            LastSentReply = mem.LastSentReply,
            RecentMessages = mem.RecentMessages.ToList(),
            RecentAiReplies = mem.RecentAiReplies.ToList(),
            PendingActionItems = mem.PendingActionItems.ToList(),
            PreviousApprovals = mem.PreviousApprovals.ToList(),
            ActiveTopics = mem.ActiveTopics.ToList(),
            AiDrafts = mem.AiDrafts.ToList(),
            UpdatedAtUtc = mem.UpdatedAtUtc
        };

    private void TrimChatsIfNeeded()
    {
        while (_memory.Count > MaxChats)
        {
            var oldest = _memory.OrderBy(kv => kv.Value.UpdatedAtUtc).First().Key;
            _memory.TryRemove(oldest, out _);
        }
    }

    private sealed class MutableMemory
    {
        public string ChatName { get; init; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string? LastSuggestedReply { get; set; }
        public string? LastSentReply { get; set; }
        public LinkedList<string> RecentMessages { get; } = new();
        public LinkedList<string> RecentAiReplies { get; } = new();
        public LinkedList<string> AiDrafts { get; } = new();
        public List<ExtractedConversationAction> PendingActionItems { get; set; } = [];
        public LinkedList<string> PreviousApprovals { get; } = new();
        public LinkedList<string> ActiveTopics { get; } = new();
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
