using System.Collections.Concurrent;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class QuestionTracker : IQuestionTracker
{
    private readonly ConcurrentDictionary<string, HashSet<string>> _pendingByChat = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> CheckUnanswered(
        string chatId,
        IReadOnlyList<WhatsAppMessage> messages,
        IReadOnlyList<string> answeredQuestions)
    {
        var answered = new HashSet<string>(answeredQuestions, StringComparer.OrdinalIgnoreCase);
        var pending = messages
            .Where(m => m.Sender == MessageSender.Contact && m.IsQuestion && !answered.Contains(m.Text))
            .Select(m => m.Text)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(chatId))
        {
            var set = _pendingByChat.GetOrAdd(chatId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            lock (set)
            {
                set.Clear();
                foreach (var q in pending)
                    set.Add(q);
            }
        }

        return pending;
    }

    public void MarkAnswered(string chatId, string questionText)
    {
        if (string.IsNullOrWhiteSpace(chatId) || string.IsNullOrWhiteSpace(questionText))
            return;

        var set = _pendingByChat.GetOrAdd(chatId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (set)
            set.Remove(questionText);
    }

    public IReadOnlyList<string> GetPending(string chatId) =>
        string.IsNullOrWhiteSpace(chatId) || !_pendingByChat.TryGetValue(chatId, out var set)
            ? []
            : set.ToList();
}
