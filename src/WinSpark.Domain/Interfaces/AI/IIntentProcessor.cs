namespace WinSpark.Domain.Interfaces.AI;

/// <summary>
/// Phase-3 extension point. No implementation in Phase-2.
/// </summary>
public interface IIntentProcessor
{
    string ProcessorId { get; }
    Task<string?> ProcessIntentAsync(string userInput, CancellationToken cancellationToken = default);
}
