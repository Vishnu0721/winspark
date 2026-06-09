using WinSpark.Domain.Entities;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IMeetingInsightRepository
{
    Task<long> InsertAsync(MeetingInsightEntity insight, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MeetingInsightEntity>> GetRecentAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MeetingInsightEntity>> GetUpcomingAsync(CancellationToken cancellationToken = default);
}
