namespace WinSpark.AI.Services.Conversation;

internal static class ConversationTopicHelper
{
    public static string DetectTopic(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "General";

        var lower = text.ToLowerInvariant();
        if (ContainsAny(lower, "invoice", "bill", "payment", "receipt"))
            return "Invoice Discussion";
        if (ContainsAny(lower, "meeting", "schedule", "calendar", "call", "zoom", "teams"))
            return "Meeting Discussion";
        if (ContainsAny(lower, "help", "issue", "problem", "error", "broken", "support", "fix"))
            return "Support Discussion";
        if (ContainsAny(lower, "project", "deliverable", "milestone", "sprint", "deadline", "report", "task"))
            return "Project Discussion";
        if (ContainsAny(lower, "update", "status", "progress"))
            return "FollowUp";
        if (ContainsAny(lower, "hi", "hello", "weekend", "family", "thanks", "thank you"))
            return "Personal Discussion";

        return "General";
    }

    public static string DetectTopicFromMessages(IEnumerable<string> messages)
    {
        var scores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var message in messages.TakeLast(20))
        {
            var topic = DetectTopic(message);
            scores.TryGetValue(topic, out var count);
            scores[topic] = count + 1;
        }

        return scores.Count == 0
            ? "General"
            : scores.OrderByDescending(kv => kv.Value).First().Key;
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.Ordinal));
}
