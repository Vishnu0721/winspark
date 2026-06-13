using System.Collections.Concurrent;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

internal static class CertificationRunStore
{
    private static readonly ConcurrentQueue<CertificationRunRecord> Runs = new();
    private static readonly ConcurrentDictionary<string, (int success, int total, double confidenceSum)> RegionStats = new();
    private static readonly ConcurrentDictionary<string, (int send, int sendProven, int verifyProven)> SendPathStats = new();
    private static readonly ConcurrentDictionary<string, int> ClusterCounts = new();
    private static ProductionCertificationReport? _lastReport;

    public static void Clear()
    {
        while (Runs.TryDequeue(out _)) { }
        RegionStats.Clear();
        SendPathStats.Clear();
        ClusterCounts.Clear();
        _lastReport = null;
    }

    public static void AddRun(CertificationRunRecord record)
    {
        Runs.Enqueue(record);
        if (!string.IsNullOrWhiteSpace(record.RootCause?.FailureCluster))
            ClusterCounts.AddOrUpdate(record.RootCause.FailureCluster, 1, (_, c) => c + 1);
        while (Runs.Count > 200)
            Runs.TryDequeue(out _);
    }

    public static void RecordRegionOutcome(string region, bool success, double confidence)
    {
        RegionStats.AddOrUpdate(region, (success ? 1 : 0, 1, confidence), (_, t) =>
            (t.success + (success ? 1 : 0), t.total + 1, t.confidenceSum + confidence));
    }

    public static void RecordSendPath(string path, bool sendProven, bool verifyProven)
    {
        SendPathStats.AddOrUpdate(path, (1, sendProven ? 1 : 0, verifyProven ? 1 : 0), (_, t) =>
            (t.send + 1, t.sendProven + (sendProven ? 1 : 0), t.verifyProven + (verifyProven ? 1 : 0)));
    }

    public static void SetLastReport(ProductionCertificationReport report) => _lastReport = report;

    public static ProductionCertificationReport? GetLastReport() => _lastReport;

    public static IReadOnlyList<CertificationRunRecord> GetRuns() => Runs.ToArray();

    public static IReadOnlyList<FailureReasonStat> GetTopClusters(int take)
    {
        var total = ClusterCounts.Values.Sum();
        if (total == 0)
            return [];

        return ClusterCounts
            .OrderByDescending(kv => kv.Value)
            .Take(take)
            .Select(kv => new FailureReasonStat
            {
                Reason = kv.Key,
                Count = kv.Value,
                Percentage = kv.Value * 100.0 / total
            })
            .ToList();
    }

    public static IReadOnlyList<OcrRegionEffectivenessEntry> GetRegionEffectiveness()
    {
        return RegionStats.Select(kv =>
        {
            var (success, total, confSum) = kv.Value;
            return new OcrRegionEffectivenessEntry
            {
                Region = kv.Key,
                Attempts = total,
                Successes = success,
                SuccessPercent = total == 0 ? 0 : success * 100.0 / total,
                AverageConfidence = total == 0 ? 0 : confSum / total
            };
        }).OrderBy(e => e.SuccessPercent).ToList();
    }

    public static IReadOnlyList<SendPathCertificationEntry> GetSendPathCertification() =>
        SendPathStats.Select(kv =>
        {
            var (attempts, sendProven, verifyProven) = kv.Value;
            return new SendPathCertificationEntry
            {
                Path = kv.Key,
                SendAttempts = attempts,
                SendProven = sendProven,
                VerifyProven = verifyProven,
                SendSuccessPercent = attempts == 0 ? 0 : sendProven * 100.0 / attempts,
                VerifySuccessPercent = attempts == 0 ? 0 : verifyProven * 100.0 / attempts
            };
        }).OrderByDescending(e => e.SendSuccessPercent).ToList();
}
