using WinSpark.Domain.Entities;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.Repositories;

public interface IAiExecutionTraceRepository
{
    Task<long> InsertAsync(AiExecutionTraceEntity trace, CancellationToken cancellationToken = default);
    Task<AiExecutionTraceEntity?> GetByTraceIdAsync(string traceId, CancellationToken cancellationToken = default);
    Task<AiDiagnosticsAnalyticsSummary> GetAnalyticsSummaryAsync(CancellationToken cancellationToken = default);
}
