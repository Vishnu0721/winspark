using WinSpark.Domain.Models.Communication;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IMeetingAnalysisEngine
{
    Task<IReadOnlyList<MeetingInsight>> AnalyzeMeetingsAsync(IReadOnlyList<ConversationContext> contexts, IReadOnlyList<MessageContext> messages, CancellationToken cancellationToken = default);
}
