using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

internal static class ReplyQualityEvaluator
{
    private static readonly string[] GenericPhrases =
    [
        "thanks for the update",
        "thanks for your message",
        "thank you for the update",
        "understood",
        "sure",
        "got it",
        "noted",
        "ok",
        "okay",
        "will do",
        "sounds good",
        "thank you",
        "appreciate the update",
        "thank you for checking in",
        "thanks for checking in"
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "or", "to", "for", "of", "in", "on", "at", "is", "it", "you", "me", "my", "your",
        "can", "could", "would", "please", "this", "that", "with", "from", "are", "was", "be", "do", "did", "have",
        "has", "had", "will", "what", "when", "where", "how", "about", "send", "get"
    };

    public static ReplyQualityEvaluation Evaluate(
        string reply,
        string latestMessage,
        string intent,
        IReadOnlyList<string> recentReplies)
    {
        var normalized = Normalize(reply);
        if (string.IsNullOrWhiteSpace(normalized))
            return Reject("Empty reply", 0.5);

        if (!intent.Equals("Greeting", StringComparison.OrdinalIgnoreCase) &&
            CountMeaningfulWords(reply) < 5)
            return Reject("Fewer than 5 meaningful words", 0.35);

        if (IsGenericReply(normalized) && !IncomingWarrantsGenericReply(latestMessage, normalized))
            return Reject("Reply is too generic", 0.4);

        if (IsPromptEcho(normalized))
            return Reject("Reply echoes prompt metadata instead of message content", 0.45);

        foreach (var prior in recentReplies)
        {
            var priorNorm = Normalize(prior);
            if (priorNorm == normalized)
                return Reject("Duplicate of a recent AI reply", 0.45);

            if (WordSimilarity(normalized, priorNorm) >= 0.85)
                return Reject("Near duplicate of a recent AI reply", 0.4);

            if (SharesOpening(normalized, priorNorm))
                return Reject("Repeated opening sentence from a recent reply", 0.25);
        }

        if (!intent.Equals("Greeting", StringComparison.OrdinalIgnoreCase) &&
            !ReferencesMessage(reply, latestMessage))
            return Reject("Does not reference the current message", 0.3);

        return new ReplyQualityEvaluation { IsAcceptable = true };
    }

    private static ReplyQualityEvaluation Reject(string reason, double penalty) => new()
    {
        IsAcceptable = false,
        RejectionReason = reason,
        ConfidencePenalty = penalty
    };

    private static bool IncomingWarrantsGenericReply(string latestMessage, string normalizedReply)
    {
        var incoming = latestMessage.ToLowerInvariant();
        if (incoming.Contains("thank", StringComparison.Ordinal) ||
            incoming.Contains("thanks", StringComparison.Ordinal))
            return normalizedReply.Contains("thank", StringComparison.Ordinal);

        if (incoming.Contains("ok", StringComparison.Ordinal) || incoming.Contains("okay", StringComparison.Ordinal))
            return normalizedReply is "ok" or "okay" or "ok." or "okay.";

        return false;
    }

    private static bool IsGenericReply(string normalized)
    {
        foreach (var phrase in GenericPhrases)
        {
            if (normalized == phrase || normalized.StartsWith(phrase + ".", StringComparison.Ordinal) ||
                normalized.StartsWith(phrase + "!", StringComparison.Ordinal))
                return true;
        }

        return normalized.Length < 28 && GenericPhrases.Any(p => normalized.Contains(p, StringComparison.Ordinal));
    }

    private static int CountMeaningfulWords(string text) =>
        text.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Count(w => w.Length > 2);

    private static bool ReferencesMessage(string reply, string latestMessage)
    {
        var keywords = ExtractKeywords(latestMessage);
        if (keywords.Count == 0)
            return CountMeaningfulWords(reply) >= 5;

        var replyLower = reply.ToLowerInvariant();
        return keywords.Any(k => replyLower.Contains(k, StringComparison.Ordinal));
    }

    private static List<string> ExtractKeywords(string message) =>
        message.ToLowerInvariant()
            .Split([' ', '\n', '\r', '\t', '?', '!', '.', ',', ';', ':'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4 && !StopWords.Contains(w))
            .Distinct()
            .Take(8)
            .ToList();

    private static bool SharesOpening(string a, string b)
    {
        var openA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3);
        var openB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3);
        return openA.SequenceEqual(openB);
    }

    private static double WordSimilarity(string a, string b)
    {
        var setA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var setB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (setA.Count == 0 || setB.Count == 0)
            return 0;

        var intersection = setA.Intersect(setB).Count();
        var union = setA.Union(setB).Count();
        return union == 0 ? 0 : (double)intersection / union;
    }

    private static bool IsPromptEcho(string normalized) =>
        normalized.StartsWith("active topic:", StringComparison.Ordinal) ||
        normalized.StartsWith("intent hint:", StringComparison.Ordinal) ||
        normalized.StartsWith("latest message from", StringComparison.Ordinal) ||
        normalized.StartsWith("you are a professional assistant", StringComparison.Ordinal) ||
        normalized.StartsWith("return json only", StringComparison.Ordinal);

    private static string Normalize(string text) =>
        text.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();
}
