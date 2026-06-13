using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IGptService
{
    AgentContext Context { get; }

    Task<GptConversationResult> GenerateReplyAsync(
        string incomingMessage,
        IReadOnlyList<string>? priorMessages = null,
        CancellationToken cancellationToken = default);
}
