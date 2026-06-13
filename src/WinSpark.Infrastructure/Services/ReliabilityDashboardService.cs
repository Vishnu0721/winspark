using Microsoft.Data.Sqlite;

using WinSpark.Domain.Constants;

using WinSpark.Domain.Interfaces.Connectors;

using WinSpark.Domain.Interfaces.Repositories;

using WinSpark.Domain.Models.Connectors;

using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Data;



namespace WinSpark.Infrastructure.Services;



public sealed class ReliabilityDashboardService : IReliabilityDashboardService

{

    private readonly SqliteConnectionFactory _connectionFactory;

    private readonly IConnectorValidationRepository _validationRepository;

    private readonly IReliabilityFailureClusterService _failureClusterService;



    public ReliabilityDashboardService(

        SqliteConnectionFactory connectionFactory,

        IConnectorValidationRepository validationRepository,

        IReliabilityFailureClusterService failureClusterService)

    {

        _connectionFactory = connectionFactory;

        _validationRepository = validationRepository;

        _failureClusterService = failureClusterService;

    }



    public async Task<ReliabilityDashboardReport> GetDashboardAsync(CancellationToken cancellationToken = default)

    {

        var cap24 = await GetCapabilityScoresAsync(TimeSpan.FromHours(24), cancellationToken).ConfigureAwait(false);

        var cap7 = await GetCapabilityScoresAsync(TimeSpan.FromDays(7), cancellationToken).ConfigureAwait(false);

        var cap30 = await GetCapabilityScoresAsync(TimeSpan.FromDays(30), cancellationToken).ConfigureAwait(false);

        var failures = await GetTopFailureReasonsAsync(cancellationToken).ConfigureAwait(false);

        var (consecutiveRuns, consecutiveProvenRate) = await GetConsecutiveHarnessProvenStatsAsync(cancellationToken).ConfigureAwait(false);

        var audit = await GetAuditReportAsync(cancellationToken).ConfigureAwait(false);
        var strategy24 = await GetStrategyRatesAsync(TimeSpan.FromHours(24), cancellationToken).ConfigureAwait(false);
        var phase96 = BuildPhase96Completion(cap24, consecutiveRuns, consecutiveProvenRate);
        var phase9a = BuildPhase9ACompletion(cap24, consecutiveRuns, consecutiveProvenRate);
        var phase9b = BuildPhase9BCompletion(cap24, consecutiveRuns, consecutiveProvenRate);
        var lastCert = CertificationRunStore.GetLastReport();
        var phase9c = BuildPhase9CCompletion(lastCert, cap24, consecutiveRuns, consecutiveProvenRate);
        var ocrFailures = OcrFailureAnalytics.GetTopCauses();
        var failureClusters = _failureClusterService.GetTopClusters(5);

        return new ReliabilityDashboardReport
        {
            Capabilities24h = cap24,
            Capabilities7d = cap7,
            Capabilities30d = cap30,
            Audit = audit,
            StrategyReliability24h = strategy24,
            Phase96Completion = phase96,
            Phase9ACompletion = phase9a,
            Phase9BCompletion = phase9b,
            Phase9CCompletion = phase9c,
            ConsecutiveHarnessRuns = consecutiveRuns,
            ConsecutiveHarnessProvenRate = consecutiveProvenRate,
            TopFailureReasons = failures,
            OcrFailureCauses = ocrFailures,
            TopFailureClusters = failureClusters,
            CertificationStatus = lastCert?.Summary ?? "Certification not run — use Run Certification (100)",
            Summary = $"24h proven — {cap24.FormatLine()} | {strategy24.FormatLine()} | Audit: {audit.ProvenSuccesses}/{audit.TotalRuns} proven"
        };

    }



    private async Task<CapabilityReliabilityScores> GetCapabilityScoresAsync(TimeSpan window, CancellationToken cancellationToken)

    {

        var since = DateTime.UtcNow - window;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            SELECT Operation, ProvenSuccess FROM WhatsAppConnectorAnalytics

            WHERE RecordedAtUtc >= $since;

            """;

        command.Parameters.AddWithValue("$since", since.ToString("O"));



        var byOp = new Dictionary<string, List<bool>>(StringComparer.OrdinalIgnoreCase);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))

            AddSample(byOp, reader.GetString(0), reader.GetInt64(1) == 1);



        var validations = await _validationRepository

            .GetRecentAsync(WinSparkConstants.WhatsAppConnectorId, 500, cancellationToken)

            .ConfigureAwait(false);

        foreach (var row in validations.Where(v => v.RanAtUtc >= since &&

                     v.StepStatus is not ("Skipped" or "PrerequisiteMissing")))

            AddSample(byOp, MapTestToOperation(row.TestName), row.ProvenSuccess);



        return new CapabilityReliabilityScores

        {

            DetectReliability = Rate(byOp, "detect"),

            ReadReliability = Rate(byOp, "read"),

            InputReliability = Rate(byOp, "input"),

            WriteReliability = Rate(byOp, "write"),

            SendReliability = Rate(byOp, "send"),

            VerifyReliability = Rate(byOp, "verify"),

            SampleCount = byOp.Values.Sum(v => v.Count)

        };

    }



    private static void AddSample(Dictionary<string, List<bool>> byOp, string operation, bool proven)

    {

        if (!byOp.TryGetValue(operation, out var list))

        {

            list = [];

            byOp[operation] = list;

        }

        list.Add(proven);

    }



    private static string MapTestToOperation(string testName) => testName switch

    {

        "Detect WhatsApp" or "Read State" or "Detect Unread" or "Chat Prerequisites" or "Capture Fingerprint" or "Validate Fingerprint" => "detect",

        "Read Messages" => "read",

        "Find Input Box" => "input",

        "Insert Message" => "write",

        "Send Message" => "send",

        "Verify Message" or "Record Evidence" => "verify",

        _ => "detect"

    };

    private async Task<StrategyReliabilityScores> GetStrategyRatesAsync(TimeSpan window, CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow - window;
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT StrategyUsed, ProvenSuccess FROM WhatsAppConnectorAnalytics
            WHERE RecordedAtUtc >= $since AND StrategyUsed IS NOT NULL;
            """;
        command.Parameters.AddWithValue("$since", since.ToString("O"));

        var keyboard = new List<bool>();
        var uia = new List<bool>();
        var ocr = new List<bool>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var strategy = reader.GetString(0);
            var proven = reader.GetInt64(1) == 1;
            if (strategy.Contains("Keyboard", StringComparison.OrdinalIgnoreCase))
                keyboard.Add(proven);
            else if (strategy.Contains("Ocr", StringComparison.OrdinalIgnoreCase) || strategy.Contains("OCR", StringComparison.Ordinal))
                ocr.Add(proven);
            else if (!string.IsNullOrWhiteSpace(strategy))
                uia.Add(proven);
        }

        return new StrategyReliabilityScores
        {
            KeyboardSuccessRate = keyboard.Count == 0 ? 0 : keyboard.Count(r => r) * 100.0 / keyboard.Count,
            UiaSuccessRate = uia.Count == 0 ? 0 : uia.Count(r => r) * 100.0 / uia.Count,
            OcrSuccessRate = ocr.Count == 0 ? 0 : ocr.Count(r => r) * 100.0 / ocr.Count,
            KeyboardSamples = keyboard.Count,
            UiaSamples = uia.Count,
            OcrSamples = ocr.Count
        };
    }

    private static Phase9CCompletionReport BuildPhase9CCompletion(
        ProductionCertificationReport? lastCert,
        CapabilityReliabilityScores caps,
        int runs,
        double provenRate)
    {
        var scores = lastCert?.CapabilityScores ?? caps;
        var certRuns = lastCert?.TotalRuns ?? runs;
        var thresholds = new (string Name, double Value, double Min)[]
        {
            ("Detect", scores.DetectReliability, 99),
            ("Read", scores.ReadReliability, 95),
            ("Input", scores.InputReliability, 95),
            ("Write", scores.WriteReliability, 95),
            ("Send", scores.SendReliability, 95),
            ("Verify", scores.VerifyReliability, 90)
        };
        var allMet = thresholds.All(t => t.Value >= t.Min);
        var isComplete = lastCert?.IsCertified == true || (certRuns >= 100 && provenRate >= 90 && allMet);
        var blocking = lastCert?.BlockingCapability ??
                       thresholds.Where(t => t.Value < t.Min).Select(t => $"{t.Name} {t.Value:F0}%<{t.Min:F0}%").FirstOrDefault();
        return new Phase9CCompletionReport
        {
            IsComplete = isComplete,
            ConsecutiveRuns = certRuns,
            Capabilities = scores,
            BlockingCapability = blocking,
            Summary = isComplete
                ? "Phase 9C complete — production certified over 100 proven runs"
                : blocking is not null
                    ? $"Phase 9C: NOT CERTIFIED — blocking: {blocking}"
                    : $"Phase 9C: {certRuns}/100 certification runs — PROVEN evidence only"
        };
    }

    private static Phase9BCompletionReport BuildPhase9BCompletion(CapabilityReliabilityScores caps, int runs, double provenRate)
    {
        var thresholds = new (string Name, double Value, double Min)[]
        {
            ("Detect", caps.DetectReliability, 99),
            ("Read", caps.ReadReliability, 95),
            ("Input", caps.InputReliability, 95),
            ("Write", caps.WriteReliability, 95),
            ("Send", caps.SendReliability, 95),
            ("Verify", caps.VerifyReliability, 90)
        };
        var allMet = thresholds.All(t => t.Value >= t.Min);
        var isComplete = runs >= 100 && provenRate >= 90 && allMet;
        var failing = thresholds.Where(t => t.Value < t.Min).Select(t => $"{t.Name} {t.Value:F0}%<{t.Min:F0}%").ToList();
        return new Phase9BCompletionReport
        {
            IsComplete = isComplete,
            ConsecutiveRuns = runs,
            Capabilities = caps,
            Summary = isComplete
                ? "Phase 9B complete — OCR-hardened reliability thresholds met over 100 proven runs"
                : failing.Count > 0
                    ? $"Phase 9B: {string.Join(", ", failing)}"
                    : $"Phase 9B: {runs}/100 runs at {provenRate:F0}% proven"
        };
    }

    private static Phase9ACompletionReport BuildPhase9ACompletion(CapabilityReliabilityScores caps, int runs, double provenRate)
    {
        var thresholds = new (string Name, double Value, double Min)[]
        {
            ("Detect", caps.DetectReliability, 99),
            ("Read", caps.ReadReliability, 95),
            ("Input", caps.InputReliability, 95),
            ("Write", caps.WriteReliability, 95),
            ("Send", caps.SendReliability, 95),
            ("Verify", caps.VerifyReliability, 90)
        };
        var allMet = thresholds.All(t => t.Value >= t.Min);
        var isComplete = runs >= 100 && provenRate >= 90 && allMet;
        var failing = thresholds.Where(t => t.Value < t.Min).Select(t => $"{t.Name} {t.Value:F0}%<{t.Min:F0}%").ToList();
        return new Phase9ACompletionReport
        {
            IsComplete = isComplete,
            ConsecutiveRuns = runs,
            Capabilities = caps,
            Summary = isComplete
                ? "Phase 9A complete — OCR-enabled reliability thresholds met over 100 runs"
                : failing.Count > 0
                    ? $"Phase 9A: {string.Join(", ", failing)}"
                    : $"Phase 9A: {runs}/100 runs at {provenRate:F0}% proven"
        };
    }

    private static Phase96CompletionReport BuildPhase96Completion(CapabilityReliabilityScores caps, int runs, double provenRate)
    {
        var thresholds = new (string Name, double Value, double Min)[]
        {
            ("Detect", caps.DetectReliability, 99),
            ("Read", caps.ReadReliability, 90),
            ("Input", caps.InputReliability, 95),
            ("Write", caps.WriteReliability, 95),
            ("Send", caps.SendReliability, 90),
            ("Verify", caps.VerifyReliability, 90)
        };
        var allMet = thresholds.All(t => t.Value >= t.Min);
        var isComplete = runs >= 100 && provenRate >= 90 && allMet;
        var failing = thresholds.Where(t => t.Value < t.Min).Select(t => $"{t.Name} {t.Value:F0}%<{t.Min:F0}%").ToList();
        return new Phase96CompletionReport
        {
            IsComplete = isComplete,
            ConsecutiveRuns = runs,
            Capabilities = caps,
            Summary = isComplete
                ? "Phase 9.6 complete — all capability thresholds met over 100 runs"
                : failing.Count > 0
                    ? $"Below threshold: {string.Join(", ", failing)}"
                    : $"{runs}/100 runs at {provenRate:F0}% proven"
        };
    }



    private static double Rate(Dictionary<string, List<bool>> byOp, string operation) =>

        !byOp.TryGetValue(operation, out var list) || list.Count == 0

            ? 0

            : list.Count(r => r) * 100.0 / list.Count;



    private async Task<ReliabilityAuditReport> GetAuditReportAsync(CancellationToken cancellationToken)

    {

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();

        command.CommandText = """

            SELECT ClaimedSuccess, ProvenSuccess FROM WhatsAppConnectorAnalytics

            ORDER BY RecordedAtUtc DESC LIMIT 500;

            """;



        var total = 0;

        var claimed = 0;

        var proven = 0;

        var falsePositives = 0;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))

        {

            total++;

            var wasClaimed = reader.FieldCount > 0 && reader.GetInt64(0) == 1;

            var wasProven = reader.FieldCount > 1 && reader.GetInt64(1) == 1;

            if (wasClaimed) claimed++;

            if (wasProven) proven++;

            if (wasClaimed && !wasProven) falsePositives++;

        }



        var falseNegatives = 0;
        var verifiedSends = 0;
        var failedSends = 0;
        try
        {
            await using var trackCmd = connection.CreateCommand();
            trackCmd.CommandText = "SELECT ProvenSend, ProvenVerify FROM MessageTrackingRecords ORDER BY CreatedAtUtc DESC LIMIT 200;";
            await using var trackReader = await trackCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await trackReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var sendOk = trackReader.GetInt64(0) == 1;
                var verifyOk = trackReader.GetInt64(1) == 1;
                if (sendOk && verifyOk) verifiedSends++;
                else if (!sendOk || !verifyOk) failedSends++;
            }
        }
        catch { /* table may not exist on first run */ }

        return new ReliabilityAuditReport
        {
            TotalRuns = total,
            ClaimedSuccesses = claimed,
            ProvenSuccesses = proven,
            VerifiedSends = verifiedSends,
            FailedSends = failedSends,
            FalsePositives = falsePositives,
            FalseNegatives = falseNegatives,

            Summary = $"{proven} proven of {claimed} claimed ({falsePositives} false positives)"

        };

    }



    private async Task<IReadOnlyList<FailureReasonStat>> GetTopFailureReasonsAsync(CancellationToken cancellationToken)

    {

        var recent = await _validationRepository

            .GetRecentAsync(WinSparkConstants.WhatsAppConnectorId, 300, cancellationToken)

            .ConfigureAwait(false);

        var failed = recent.Where(r => !r.ProvenSuccess && !string.IsNullOrWhiteSpace(r.FailureReason)).ToList();

        if (failed.Count == 0)

            return [];



        var grouped = failed

            .GroupBy(r => NormalizeFailureReason(r.FailureReason!))

            .OrderByDescending(g => g.Count())

            .Take(5)

            .Select(g => new FailureReasonStat

            {

                Reason = g.Key,

                Count = g.Count(),

                Percentage = g.Count() * 100.0 / failed.Count

            })

            .ToList();

        return grouped;

    }



    private async Task<(int runs, double rate)> GetConsecutiveHarnessProvenStatsAsync(CancellationToken cancellationToken)

    {

        var recent = await _validationRepository

            .GetRecentAsync(WinSparkConstants.WhatsAppConnectorId, 1000, cancellationToken)

            .ConfigureAwait(false);

        var runs = recent.Where(r => !string.IsNullOrWhiteSpace(r.RunId))

            .GroupBy(r => r.RunId!)

            .OrderByDescending(g => g.Max(x => x.RanAtUtc))

            .Take(100)

            .ToList();

        if (runs.Count == 0)

            return (0, 0);



        var scored = runs.Select(g =>

        {

            var actionable = g.Where(x => x.StepStatus is not ("Skipped" or "PrerequisiteMissing")).ToList();

            if (actionable.Count == 0)

                return 0.0;

            return actionable.Count(x => x.ProvenSuccess) * 100.0 / actionable.Count;

        }).ToList();



        return (runs.Count, scored.Average());

    }



    private static string NormalizeFailureReason(string reason)

    {

        if (reason.Contains("Open a chat", StringComparison.OrdinalIgnoreCase) ||

            reason.Contains("No chat open", StringComparison.OrdinalIgnoreCase))

            return "No Chat Open";

        if (reason.Contains("input control not", StringComparison.OrdinalIgnoreCase) ||

            reason.Contains("Input control not", StringComparison.OrdinalIgnoreCase))

            return "Input Not Found";

        if (reason.Contains("not confirmed", StringComparison.OrdinalIgnoreCase))

            return "Write Not Confirmed";

        if (reason.Contains("not visible", StringComparison.OrdinalIgnoreCase))

            return "Verify — Message Not Visible";

        if (reason.Contains("selector", StringComparison.OrdinalIgnoreCase))

            return "Selector Failed";

        return reason.Length > 48 ? reason[..48] : reason;

    }

}


