namespace WinSpark.Domain.Interfaces.AI;

public interface IAgent
{
    string AgentId { get; }
    string DisplayName { get; }
    string Description { get; }
    bool IsEnabled { get; }
    Task<string?> ProcessAsync(string input, CancellationToken cancellationToken = default);
}
