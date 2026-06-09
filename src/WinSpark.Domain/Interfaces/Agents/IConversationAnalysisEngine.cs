using WinSpark.Domain.Models.Communication;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IConversationAnalysisEngine
{
    Task<ConversationSummary> AnalyzeConversationAsync(ConversationContext context, IReadOnlyList<MessageContext> messages, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConversationSummary>> AnalyzeAllAsync(IReadOnlyList<ConversationContext> contexts, IReadOnlyList<MessageContext> messages, CancellationToken cancellationToken = default);
}
