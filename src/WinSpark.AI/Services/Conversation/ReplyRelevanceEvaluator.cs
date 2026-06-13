using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public static class ReplyRelevanceEvaluator
{
    private static readonly string[] GenericPhrases =
    [
        "thanks for the update",
        "thanks for your message",
        "thank you for the update",
        "understood",
        "sounds good",
        "noted",
        "okay",
        "ok",
        "sure",
        "thanks"
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "or", "to", "for", "of", "in", "on", "at", "is", "it", "you", "me", "my", "your",
        "can", "could", "would", "please", "this", "that", "with", "from", "are", "was", "be", "do", "did", "have",
        "has", "had", "will", "what", "when", "where", "how", "about", "send", "get", "any", "still"
    };

    public static ReplyRelevanceResult Evaluate(
        string reply,
        string latestMessage,
        string intent,
        string? activeTopic = null,
        IReadOnlyList<TrackedCommitment>? openCommitments = null)
    {
        var normalizedReply = Normalize(reply);
        if (string.IsNullOrWhiteSpace(normalizedReply))
        {
            return new ReplyRelevanceResult
            {
                IsRelevant = false,
                Score = 0,
                IsGeneric = true,
                Reason = "Empty reply"
            };
        }

        var requiresSpecificity = MessageRequiresSpecificReply(latestMessage, intent);
        var isGeneric = IsGenericReply(normalizedReply);
        var referencesTopic = ReferencesTopic(reply, latestMessage, activeTopic);
        var referencesRequest = ReferencesRequest(reply, latestMessage, intent);
        var referencesQuestion = ReferencesQuestion(reply, latestMessage, intent);
        var referencesCommitment = ReferencesCommitment(reply, openCommitments, intent);

        if (requiresSpecificity && isGeneric)
        {
            return new ReplyRelevanceResult
            {
                IsRelevant = false,
                Score = 0.15,
                IsGeneric = true,
                Reason = "Generic reply to a specific message",
                ReferencesTopic = referencesTopic,
                ReferencesRequest = referencesRequest,
                ReferencesQuestion = referencesQuestion,
                ReferencesCommitment = referencesCommitment
            };
        }

        if (intent.Equals("FollowUp", StringComparison.OrdinalIgnoreCase) && openCommitments?.Count > 0)
        {
            if (!referencesCommitment && !referencesTopic)
            {
                return new ReplyRelevanceResult
                {
                    IsRelevant = false,
                    Score = 0.25,
                    IsGeneric = isGeneric,
                    Reason = "Follow-up reply does not reference prior commitment or topic",
                    ReferencesTopic = referencesTopic,
                    ReferencesRequest = referencesRequest,
                    ReferencesQuestion = referencesQuestion,
                    ReferencesCommitment = referencesCommitment
                };
            }
        }

        var keywordHit = ReferencesMessageKeywords(reply, latestMessage);
        var score = 0.4;
        if (referencesTopic) score += 0.2;
        if (referencesRequest) score += 0.15;
        if (referencesQuestion) score += 0.15;
        if (referencesCommitment) score += 0.2;
        if (keywordHit) score += 0.1;
        score = Math.Min(1.0, score);

        var isRelevant = score >= 0.55 &&
                         (!requiresSpecificity || keywordHit || referencesRequest || referencesQuestion || referencesCommitment);

        return new ReplyRelevanceResult
        {
            IsRelevant = isRelevant,
            Score = score,
            IsGeneric = isGeneric,
            Reason = isRelevant ? "Reply references message context" : "Reply lacks sufficient context reference",
            ReferencesTopic = referencesTopic,
            ReferencesRequest = referencesRequest,
            ReferencesQuestion = referencesQuestion,
            ReferencesCommitment = referencesCommitment
        };
    }

    public static bool IsGenericReplyText(string reply) => IsGenericReply(Normalize(reply));

    private static bool MessageRequiresSpecificReply(string message, string intent)
    {
        if (intent.Equals("Greeting", StringComparison.OrdinalIgnoreCase))
            return false;

        if (message.Contains('?') ||
            intent is "Question" or "Request" or "Invoice" or "Meeting" or "Task" or "Support" or "FollowUp")
            return true;

        return message.Contains("please", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("can you", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("could you", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReferencesTopic(string reply, string message, string? activeTopic)
    {
        var topicTerms = new List<string>();
        if (!string.IsNullOrWhiteSpace(activeTopic))
            topicTerms.AddRange(ExtractKeywords(activeTopic));

        topicTerms.AddRange(ExtractKeywords(message));
        if (topicTerms.Count == 0)
            return false;

        var replyLower = reply.ToLowerInvariant();
        return topicTerms.Any(t => replyLower.Contains(t, StringComparison.Ordinal));
    }

    private static bool ReferencesRequest(string reply, string message, string intent)
    {
        if (!intent.Equals("Request", StringComparison.OrdinalIgnoreCase) &&
            !message.Contains("can you", StringComparison.OrdinalIgnoreCase) &&
            !message.Contains("could you", StringComparison.OrdinalIgnoreCase) &&
            !message.Contains("please", StringComparison.OrdinalIgnoreCase))
            return false;

        return ReferencesMessageKeywords(reply, message);
    }

    private static bool ReferencesQuestion(string reply, string message, string intent)
    {
        if (!message.Contains('?') && !intent.Equals("Question", StringComparison.OrdinalIgnoreCase) &&
            !intent.Equals("Meeting", StringComparison.OrdinalIgnoreCase))
            return false;

        return ReferencesMessageKeywords(reply, message) ||
               reply.Contains('?') ||
               reply.Contains("time", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReferencesCommitment(
        string reply,
        IReadOnlyList<TrackedCommitment>? commitments,
        string intent)
    {
        if (commitments is null || commitments.Count == 0)
            return false;

        var replyLower = reply.ToLowerInvariant();
        foreach (var commitment in commitments)
        {
            foreach (var keyword in ExtractKeywords(commitment.Promise))
            {
                if (replyLower.Contains(keyword, StringComparison.Ordinal))
                    return true;
            }
        }

        return intent.Equals("FollowUp", StringComparison.OrdinalIgnoreCase) &&
               (replyLower.Contains("earlier", StringComparison.Ordinal) ||
                replyLower.Contains("mentioned", StringComparison.Ordinal) ||
                replyLower.Contains("working on", StringComparison.Ordinal) ||
                replyLower.Contains("still", StringComparison.Ordinal));
    }

    private static bool ReferencesMessageKeywords(string reply, string message)
    {
        var keywords = ExtractKeywords(message);
        if (keywords.Count == 0)
            return reply.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 5;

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

    private static string Normalize(string text) =>
        text.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();
}
