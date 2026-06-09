using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IActionItemEngine
{
    Task<IReadOnlyList<ExtractedActionItem>> ExtractActionItemsAsync(IReadOnlyList<ConversationContext> contexts, IReadOnlyList<MessageContext> messages, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DraftAutomationRule>> CreateDraftAutomationsAsync(IReadOnlyList<ExtractedActionItem> actionItems, CancellationToken cancellationToken = default);
}
