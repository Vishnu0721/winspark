using System.Collections.Concurrent;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class CommitmentTracker : ICommitmentTracker
{
    private readonly ConcurrentDictionary<string, List<TrackedCommitment>> _commitments = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] CommitmentTriggers =
    [
        "i'll", "i will", "i can", "i'll send", "i'll share", "i'll update",
        "will do", "sending", "i am working", "working on it", "will send",
        "will share", "will update", "will get back", "will check",
        "let me", "i'll look", "i'll check", "i'll get"
    ];

    private static readonly string[] FollowUpTriggers =
    [
        "any update", "did you", "have you", "still waiting", "when will", "status"
    ];

    public void MarkCommitmentIfDetected(string replyText, string chatId)
    {
        if (string.IsNullOrWhiteSpace(replyText) || string.IsNullOrWhiteSpace(chatId))
            return;

        var lower = replyText.ToLowerInvariant();
        if (!CommitmentTriggers.Any(t => lower.Contains(t, StringComparison.Ordinal)))
            return;

        var list = _commitments.GetOrAdd(chatId, _ => []);
        lock (list)
        {
            list.Add(new TrackedCommitment
            {
                Promise = replyText,
                CreatedAt = DateTime.UtcNow,
                ChatId = chatId,
                Status = CommitmentStatus.Open
            });
        }
    }

    public bool IsFollowUp(string messageText) =>
        !string.IsNullOrWhiteSpace(messageText) &&
        FollowUpTriggers.Any(t => messageText.Contains(t, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<TrackedCommitment> GetOpen(string chatId) =>
        string.IsNullOrWhiteSpace(chatId) || !_commitments.TryGetValue(chatId, out var list)
            ? []
            : list.Where(c => c.Status == CommitmentStatus.Open).ToList();

    public void Complete(string chatId, string commitmentText)
    {
        if (string.IsNullOrWhiteSpace(chatId) || !_commitments.TryGetValue(chatId, out var list))
            return;

        lock (list)
        {
            var match = list.FirstOrDefault(c =>
                c.Promise.Contains(commitmentText, StringComparison.OrdinalIgnoreCase) ||
                commitmentText.Contains(c.Promise, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                match.Status = CommitmentStatus.Completed;
        }
    }
}
