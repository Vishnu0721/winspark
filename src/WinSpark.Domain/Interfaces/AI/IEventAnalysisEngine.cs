using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IEventAnalysisEngine
{
    Task<EventAnalysisResult> AnalyzeEventAsync(EventEntity eventEntity, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EventAnalysisResult>> AnalyzeRecentEventsAsync(int limit = 20, CancellationToken cancellationToken = default);
}
