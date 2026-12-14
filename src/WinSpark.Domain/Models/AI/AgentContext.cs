using WinSpark.Domain.Utilities;

namespace WinSpark.Domain.Models.AI;

/// <summary>
/// In-memory conversation context for a single application session.
/// Uses existing <see cref="ChatMessage"/> for OpenAI-compatible payloads.
/// </summary>
public sealed class AgentContext
{
    public const int MaxHistoryMessages = 20;

    public const string DefaultSystemPrompt =
        "You are texting on WhatsApp as a real person — not an AI tutor or assistant.\n" +
        "Reply ONLY to the latest incoming message, the way a friend would text back.\n" +
        "Sound human and casual: use contractions, an everyday tone, and match the other person's energy, length, and style.\n" +
        "Keep it short — usually one or two sentences, like a real text. Skip greetings/sign-offs unless they fit.\n" +
        "Never sound corporate or robotic. Avoid filler like 'I'll get back to you shortly', 'How can I help you today?', or 'Thanks for your message'.\n" +
        "Don't over-explain, don't translate or restate their message, and don't continue their lecture or announce their next topic as if you were them.\n" +
        "CRITICAL: Reply in the same language as the latest message. Do NOT translate it — respond naturally as a human would in chat.\n" +
        "Never return empty responses.";

    private readonly object _lock = new();
    private readonly List<ChatMessage> _history = [];

    public AgentContext(string? systemPrompt = null) =>
        SystemPrompt = string.IsNullOrWhiteSpace(systemPrompt) ? DefaultSystemPrompt : systemPrompt.Trim();

    public string SystemPrompt { get; }

    public int MessageCount
    {
        get { lock (_lock) return _history.Count; }
    }

    public IReadOnlyList<ChatMessage> GetHistory()
    {
        lock (_lock)
            return _history.ToList();
    }

    public void Clear()
    {
        lock (_lock)
            _history.Clear();
    }

    public void AddUserMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        lock (_lock)
        {
            _history.Add(new ChatMessage { Role = "user", Content = message.Trim() });
            TrimHistory();
        }
    }

    public void AddAssistantMessage(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return;

        lock (_lock)
        {
            _history.Add(new ChatMessage { Role = "assistant", Content = reply.Trim() });
            TrimHistory();
        }
    }

    /// <summary>Loads OCR-extracted WhatsApp thread (incoming=user, outgoing=assistant).</summary>
    public void LoadWhatsAppThread(IReadOnlyList<WhatsAppMessage> messages, int maxMessages = MaxHistoryMessages)
    {
        lock (_lock)
        {
            _history.Clear();
            foreach (var message in WhatsAppThreadHelper.ToChatMessages(messages, maxMessages))
                _history.Add(message);
        }
    }

    /// <summary>
    /// Builds an OpenAI Chat Completions payload: system prompt first, then chronological history.
    /// </summary>
    public ChatCompletionRequest BuildPayload(
        int? maxTokens = 512,
        double temperature = 0.3,
        string? systemPromptOverride = null)
    {
        lock (_lock)
        {
            return new ChatCompletionRequest
            {
                SystemPrompt = string.IsNullOrWhiteSpace(systemPromptOverride) ? SystemPrompt : systemPromptOverride,
                Messages = _history.ToList(),
                MaxTokens = maxTokens,
                Temperature = temperature
            };
        }
    }

    private void TrimHistory()
    {
        if (_history.Count <= MaxHistoryMessages)
            return;

        var remove = _history.Count - MaxHistoryMessages;
        _history.RemoveRange(0, remove);
    }
}
