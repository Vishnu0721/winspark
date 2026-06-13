using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Utilities;

/// <summary>Maps extracted WhatsApp bubbles to OpenAI-style chat roles for GPT context.</summary>
public static class WhatsAppThreadHelper
{
    public const int DefaultMaxThreadMessages = 20;

    public static List<ChatMessage> ToChatMessages(
        IReadOnlyList<WhatsAppMessage> messages,
        int maxMessages = DefaultMaxThreadMessages)
    {
        if (messages.Count == 0)
            return [];

        return messages
            .Where(m => !string.IsNullOrWhiteSpace(m.Text))
            .TakeLast(maxMessages)
            .Select(m =>
            {
                var content = WhatsAppOcrQualityHelper.CleanMessageText(m.Text);
                if (string.IsNullOrWhiteSpace(content))
                    return null;

                return new ChatMessage
                {
                    Role = m.Sender == MessageSender.Us ? "assistant" : "user",
                    Content = content
                };
            })
            .Where(m => m is not null)
            .Cast<ChatMessage>()
            .ToList();
    }
}
