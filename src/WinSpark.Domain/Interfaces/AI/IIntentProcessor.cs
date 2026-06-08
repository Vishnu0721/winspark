using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IIntentProcessor
{
    string ProcessorId { get; }
    Task<IntentProcessingResult> ProcessIntentAsync(string userInput, CancellationToken cancellationToken = default);
}
