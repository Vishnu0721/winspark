using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class ReadReliabilityEngine : IReadReliabilityEngine
{
    private readonly SqliteStrategyMetricStore _metrics;
    private readonly IWhatsAppConnectorAnalytics _analytics;

    public ReadReliabilityEngine(SqliteStrategyMetricStore metrics, IWhatsAppConnectorAnalytics analytics)
    {
        _metrics = metrics;
        _analytics = analytics;
    }

    public async Task<ReadReliabilityDecision> GetAdaptiveStrategyOrderAsync(CancellationToken cancellationToken = default)
    {
        var all = await _metrics.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var ranked = all
            .Select(m => new
            {
                m.Name,
                Rate = m.Success + m.Fail == 0 ? 0.5 : m.Success * 1.0 / (m.Success + m.Fail)
            })
            .OrderByDescending(x => x.Rate)
            .ThenByDescending(x => x.Name == WhatsAppReadStrategies.SavedSelectors)
            .ToList();

        var defaults = WhatsAppReadStrategies.PriorityOrder.ToList();
        var order = ranked.Select(r => r.Name)
            .Concat(defaults)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var best = ranked.FirstOrDefault();
        return new ReadReliabilityDecision
        {
            StrategyOrder = order,
            BestStrategy = best?.Name ?? WhatsAppReadStrategies.SavedSelectors,
            BestSuccessRate = best?.Rate ?? 0
        };
    }

    public async Task RecordReadOutcomeAsync(string strategy, string? selectorId, bool success, double durationMs, CancellationToken cancellationToken = default)
    {
        await _metrics.RecordAsync(strategy, success, cancellationToken).ConfigureAwait(false);
        await _analytics.RecordOperationAsync("read", success, strategy, cancellationToken).ConfigureAwait(false);
        _ = durationMs;
        _ = selectorId;
    }
}
