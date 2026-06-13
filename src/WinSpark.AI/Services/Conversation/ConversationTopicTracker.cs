using WinSpark.Domain.Interfaces.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationTopicTracker : IConversationTopicTracker
{
    public string CurrentTopic { get; private set; } = "General";

    public string DetectTopic(string messageText)
    {
        CurrentTopic = string.IsNullOrWhiteSpace(messageText)
            ? "General"
            : ConversationTopicHelper.DetectTopic(messageText);
        return CurrentTopic;
    }
}
