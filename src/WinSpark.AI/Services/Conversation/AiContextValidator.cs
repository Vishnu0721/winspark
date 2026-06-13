using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

internal static class AiContextValidator
{
    public static AiContextValidationResult Validate(
        IntelligenceConversationContext context,
        ConversationStateSnapshot? state,
        IReadOnlyList<ExtractedConversationAction> actions,
        string? memorySnapshot)
    {
        var warnings = new List<string>();
        var historyCount = context.PreviousMessages.Count + (string.IsNullOrWhiteSpace(context.LatestMessage) ? 0 : 1);

        if (string.IsNullOrWhiteSpace(context.LatestMessage))
            warnings.Add("Latest message is missing");

        if (historyCount < 2)
            warnings.Add("Conversation history has fewer than 2 messages");

        if (state is null || string.IsNullOrWhiteSpace(state.ActiveTopic) || state.ActiveTopic == "General")
            warnings.Add("Topic is missing or generic");

        if (string.IsNullOrWhiteSpace(memorySnapshot))
            warnings.Add("Memory snapshot is empty");

        if (state is not null && state.Commitments.Count == 0 && state.OpenQuestions.Count == 0 && actions.Count == 0)
            warnings.Add("No commitments, questions, or action items in state");

        return new AiContextValidationResult
        {
            IsValid = warnings.Count == 0,
            HasLatestMessage = !string.IsNullOrWhiteSpace(context.LatestMessage),
            HistoryCount = historyCount,
            HasTopic = state is not null && !string.IsNullOrWhiteSpace(state.ActiveTopic),
            HasMemory = !string.IsNullOrWhiteSpace(memorySnapshot),
            CommitmentCount = state?.Commitments.Count(c => c.Status == "Open") ?? 0,
            QuestionCount = state?.OpenQuestions.Count ?? 0,
            ActionItemCount = actions.Count,
            Warnings = warnings
        };
    }
}
