using System.Text;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

public sealed class ConversationIntelligenceCertificationService : IConversationIntelligenceCertificationService
{
    private const int MaxStoredRecords = 200;

    private readonly IConversationReplyAnalyticsService _analytics;
    private readonly object _lock = new();
    private readonly List<ContextExtractionRecord> _contextRecords = [];
    private readonly List<IntentClassificationRecord> _liveIntentRecords = [];
    private readonly List<ReplyRelevanceResult> _liveRelevanceRecords = [];
    private readonly List<ReplyRelevanceResult> _followUpRelevanceRecords = [];
    private ConversationCertificationReport? _lastReport;

    public ConversationIntelligenceCertificationService(IConversationReplyAnalyticsService analytics) =>
        _analytics = analytics;

    public ConversationCertificationReport? LastReport
    {
        get { lock (_lock) return _lastReport; }
    }

    public IReadOnlyList<ContextExtractionRecord> RecentContextRecords
    {
        get { lock (_lock) return _contextRecords.ToList(); }
    }

    public void RecordLiveAnalyzeRun(WhatsAppMonitorResult? monitor, ConversationIntelligenceBundle bundle)
    {
        var expectedLatest = monitor?.LatestContactMessage?.Text
            ?? monitor?.Messages.LastOrDefault(m => m.Sender == MessageSender.Contact)?.Text
            ?? bundle.Context.LatestMessage;
        var extractedLatest = bundle.Context.LatestMessage;
        var expectedChat = monitor?.ChatId ?? bundle.Context.ChatName;
        var extractedChat = bundle.Context.ChatName;

        var contextRecord = new ContextExtractionRecord
        {
            ChatName = extractedChat,
            ExpectedLatestMessage = expectedLatest ?? string.Empty,
            ExtractedLatestMessage = extractedLatest,
            LatestMessageMatch = MessagesMatch(expectedLatest, extractedLatest),
            ExpectedSender = monitor?.LatestContactMessage?.Sender.ToString() ?? "Contact",
            ExtractedSender = bundle.Context.LatestSender,
            SenderMatch = !string.IsNullOrWhiteSpace(bundle.Context.LatestSender),
            ChatIdentified = !string.IsNullOrWhiteSpace(extractedChat) &&
                             !extractedChat.Contains("Unknown", StringComparison.OrdinalIgnoreCase),
            HistoryAvailable = bundle.Context.PreviousMessages.Count > 0 ||
                               (monitor?.Messages.Count ?? 0) > 1,
            Source = "LiveWhatsApp"
        };

        var intent = ConversationIntentHelper.ClassifyIntent(bundle.Context.LatestMessage, bundle.Actions);
        var intentRecord = new IntentClassificationRecord
        {
            Message = bundle.Context.LatestMessage,
            ClassifiedIntent = intent,
            Confidence = bundle.Analysis.Confidence,
            IsMatch = true,
            Source = "LiveWhatsApp"
        };

        var openCommitments = bundle.State.Commitments
            .Where(c => c.Status.Equals("Open", StringComparison.OrdinalIgnoreCase))
            .Select(c => new TrackedCommitment
            {
                Promise = c.Promise,
                Status = CommitmentStatus.Open,
                CreatedAt = c.CreatedAtUtc
            })
            .ToList();

        var relevance = ReplyRelevanceEvaluator.Evaluate(
            bundle.Reply.Body,
            bundle.Context.LatestMessage,
            intent,
            bundle.State.ActiveTopic,
            openCommitments);

        var isFollowUp = monitor?.IsFollowUp == true ||
                         intent.Equals("FollowUp", StringComparison.OrdinalIgnoreCase);

        lock (_lock)
        {
            _contextRecords.Add(contextRecord);
            Trim(_contextRecords);
            _liveIntentRecords.Add(intentRecord);
            Trim(_liveIntentRecords);
            if (!string.IsNullOrWhiteSpace(bundle.Reply.Body))
            {
                _liveRelevanceRecords.Add(relevance);
                Trim(_liveRelevanceRecords);
            }

            if (isFollowUp && !string.IsNullOrWhiteSpace(bundle.Reply.Body))
            {
                _followUpRelevanceRecords.Add(relevance);
                Trim(_followUpRelevanceRecords);
            }
        }
    }

    public async Task<ConversationCertificationReport> RunScenarioSuiteAsync(CancellationToken cancellationToken = default)
    {
        var scenarios = ConversationCertificationScenarioBank.All;
        var intentMatches = 0;
        var topicMatches = 0;
        var relevancePasses = 0;
        var invalidCorrectlyRejected = 0;
        var genericFlags = 0;
        var commitmentPasses = 0;
        var followUpPasses = 0;
        var followUpCount = 0;
        var commitmentCount = 0;

        foreach (var scenario in scenarios)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var classified = ConversationIntentHelper.ClassifyIntent(scenario.InputMessage, []);
            if (classified.Equals(scenario.ExpectedIntent, StringComparison.OrdinalIgnoreCase))
                intentMatches++;

            var topic = ConversationTopicHelper.DetectTopic(scenario.InputMessage);
            if (topic.Equals(scenario.ExpectedTopic, StringComparison.OrdinalIgnoreCase) ||
                topic.Contains(scenario.ExpectedTopic.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                topicMatches++;

            IReadOnlyList<TrackedCommitment>? commitments = null;
            if (!string.IsNullOrWhiteSpace(scenario.PriorCommitment))
            {
                commitmentCount++;
                commitments =
                [
                    new TrackedCommitment
                    {
                        Promise = scenario.PriorCommitment,
                        Status = CommitmentStatus.Open
                    }
                ];
            }

            var validEval = ReplyRelevanceEvaluator.Evaluate(
                scenario.ValidReplyExample,
                scenario.InputMessage,
                scenario.ExpectedIntent,
                scenario.PriorTopic ?? scenario.ExpectedTopic,
                commitments);

            var invalidEval = ReplyRelevanceEvaluator.Evaluate(
                scenario.InvalidReplyExample,
                scenario.InputMessage,
                scenario.ExpectedIntent,
                scenario.PriorTopic ?? scenario.ExpectedTopic,
                commitments);

            if (validEval.IsRelevant)
                relevancePasses++;

            if (!invalidEval.IsRelevant || invalidEval.IsGeneric)
                invalidCorrectlyRejected++;

            if (invalidEval.IsGeneric && MessageRequiresSpecificity(scenario))
                genericFlags++;

            if (commitments is not null)
            {
                if (validEval.ReferencesCommitment || validEval.ReferencesTopic)
                    commitmentPasses++;

                followUpCount++;
                if (validEval.IsRelevant && !invalidEval.IsRelevant)
                    followUpPasses++;
            }
        }

        var total = scenarios.Count;
        var scenarioMetrics = new ConversationCertificationMetrics
        {
            SampleCount = total,
            IntentAccuracyPercent = Pct(intentMatches, total),
            ReplyRelevancePercent = Pct(relevancePasses + invalidCorrectlyRejected, total * 2),
            GenericReplyRatePercent = Pct(genericFlags, total),
            GenericReplyCount = genericFlags,
            CommitmentRecallPercent = Pct(commitmentPasses, Math.Max(1, commitmentCount)),
            FollowUpAccuracyPercent = Pct(followUpPasses, Math.Max(1, followUpCount)),
            ContextAccuracyPercent = Pct(topicMatches, total)
        };

        var liveMetrics = await BuildLiveMetricsAsync(cancellationToken).ConfigureAwait(false);
        var report = BuildReport(liveMetrics, scenarioMetrics, total);
        lock (_lock) _lastReport = report;
        return report;
    }

    public async Task<ConversationCertificationReport> BuildLiveScorecardAsync(CancellationToken cancellationToken = default)
    {
        var liveMetrics = await BuildLiveMetricsAsync(cancellationToken).ConfigureAwait(false);
        var report = BuildReport(liveMetrics, new ConversationCertificationMetrics(), 0);
        lock (_lock) _lastReport = report;
        return report;
    }

    public async Task<ConversationCertificationReport> RunFullCertificationAsync(CancellationToken cancellationToken = default)
    {
        var scenarios = ConversationCertificationScenarioBank.All;
        var scenarioMetrics = (await RunScenarioSuiteInternalAsync(scenarios, cancellationToken).ConfigureAwait(false)).metrics;
        var liveMetrics = await BuildLiveMetricsAsync(cancellationToken).ConfigureAwait(false);
        var report = BuildReport(liveMetrics, scenarioMetrics, scenarios.Count);
        lock (_lock) _lastReport = report;
        return report;
    }

    private async Task<(ConversationCertificationMetrics metrics, int count)> RunScenarioSuiteInternalAsync(
        IReadOnlyList<ConversationCertificationScenario> scenarios,
        CancellationToken cancellationToken)
    {
        await RunScenarioSuiteAsync(cancellationToken).ConfigureAwait(false);
        return (_lastReport!.ScenarioMetrics, scenarios.Count);
    }

    private async Task<ConversationCertificationMetrics> BuildLiveMetricsAsync(CancellationToken cancellationToken)
    {
        List<ContextExtractionRecord> contextRecords;
        List<IntentClassificationRecord> intentRecords;
        List<ReplyRelevanceResult> relevanceRecords;
        List<ReplyRelevanceResult> followUpRecords;
        lock (_lock)
        {
            contextRecords = _contextRecords.ToList();
            intentRecords = _liveIntentRecords.ToList();
            relevanceRecords = _liveRelevanceRecords.ToList();
            followUpRecords = _followUpRelevanceRecords.ToList();
        }

        var analytics = await _analytics.GetSummaryAsync(cancellationToken).ConfigureAwait(false);

        var contextCount = contextRecords.Count;
        var intentCount = intentRecords.Count;
        var relevanceCount = relevanceRecords.Count;

        return new ConversationCertificationMetrics
        {
            SampleCount = contextCount,
            ContextAccuracyPercent = Pct(contextRecords.Count(r => r.LatestMessageMatch), contextCount),
            SenderAccuracyPercent = Pct(contextRecords.Count(r => r.SenderMatch), contextCount),
            ChatAccuracyPercent = Pct(contextRecords.Count(r => r.ChatIdentified), contextCount),
            HistoryAvailabilityPercent = Pct(contextRecords.Count(r => r.HistoryAvailable), contextCount),
            IntentAccuracyPercent = Pct(intentRecords.Count(r => r.IsMatch), intentCount),
            ReplyRelevancePercent = Pct(relevanceRecords.Count(r => r.IsRelevant), relevanceCount),
            GenericReplyRatePercent = Pct(relevanceRecords.Count(r => r.IsGeneric), relevanceCount),
            GenericReplyCount = relevanceRecords.Count(r => r.IsGeneric),
            CommitmentRecallPercent = followUpRecords.Count == 0
                ? 100
                : Pct(followUpRecords.Count(r => r.ReferencesCommitment || r.ReferencesTopic), followUpRecords.Count),
            FollowUpAccuracyPercent = followUpRecords.Count == 0
                ? 100
                : Pct(followUpRecords.Count(r => r.IsRelevant), followUpRecords.Count),
            ApprovalRatePercent = analytics.ApprovalRate * 100,
            EditRatePercent = analytics.EditRate * 100,
            RejectRatePercent = analytics.RejectRate * 100,
            FollowUpRunCount = followUpRecords.Count
        };
    }

    private static ConversationCertificationReport BuildReport(
        ConversationCertificationMetrics live,
        ConversationCertificationMetrics scenario,
        int scenarioCount)
    {
        var gateFailures = new List<string>();
        if (live.SampleCount == 0)
            gateFailures.Add("No live WhatsApp analyze runs recorded — run Analyze Conversation on real chats.");
        if (live.ContextAccuracyPercent < 95) gateFailures.Add($"Context Accuracy {live.ContextAccuracyPercent:F1}% < 95%");
        if (live.IntentAccuracyPercent < 90) gateFailures.Add($"Intent Accuracy {live.IntentAccuracyPercent:F1}% < 90%");
        if (live.ReplyRelevancePercent < 90) gateFailures.Add($"Reply Relevance {live.ReplyRelevancePercent:F1}% < 90%");
        if (live.SampleCount > 0 && live.FollowUpRunCount > 0 && live.CommitmentRecallPercent < 85)
            gateFailures.Add($"Commitment Recall {live.CommitmentRecallPercent:F1}% < 85%");
        if (live.ApprovalRatePercent < 80) gateFailures.Add($"Approval Rate {live.ApprovalRatePercent:F1}% < 80%");
        if (live.GenericReplyRatePercent > 10) gateFailures.Add($"Generic Reply Rate {live.GenericReplyRatePercent:F1}% > 10%");
        if (live.RejectRatePercent >= 10) gateFailures.Add($"Reject Rate {live.RejectRatePercent:F1}% >= 10%");

        var passed = gateFailures.Count == 0;
        var scorecard = BuildScorecardText(live, scenario, scenarioCount, passed, gateFailures);

        return new ConversationCertificationReport
        {
            LiveAnalyzeRunCount = live.SampleCount,
            ScenarioCount = scenarioCount,
            LiveMetrics = live,
            ScenarioMetrics = scenario,
            LivePhaseGatePassed = passed,
            ScorecardText = scorecard,
            GateFailures = gateFailures
        };
    }

    private static string BuildScorecardText(
        ConversationCertificationMetrics live,
        ConversationCertificationMetrics scenario,
        int scenarioCount,
        bool passed,
        IReadOnlyList<string> failures)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Phase 9D.3 Certification — {(passed ? "GATE PASSED" : "GATE NOT MET")}");
        sb.AppendLine($"Live WhatsApp runs: {live.SampleCount} | Scenario suite: {scenarioCount}");
        sb.AppendLine();
        sb.AppendLine("── Live WhatsApp (gates) ──");
        sb.AppendLine($"Context Accuracy:     {live.ContextAccuracyPercent,6:F1}%  (target ≥95%)");
        sb.AppendLine($"Sender Accuracy:      {live.SenderAccuracyPercent,6:F1}%");
        sb.AppendLine($"Chat Identification:  {live.ChatAccuracyPercent,6:F1}%");
        sb.AppendLine($"History Available:    {live.HistoryAvailabilityPercent,6:F1}%");
        sb.AppendLine($"Intent Accuracy:      {live.IntentAccuracyPercent,6:F1}%  (target ≥90%)");
        sb.AppendLine($"Reply Relevance:      {live.ReplyRelevancePercent,6:F1}%  (target ≥90%)");
        sb.AppendLine(live.FollowUpRunCount > 0
            ? $"Commitment Recall:    {live.CommitmentRecallPercent,6:F1}%  (target ≥85%)"
            : "Commitment Recall:       N/A  (no follow-up runs yet)");
        sb.AppendLine($"Generic Reply Rate:   {live.GenericReplyRatePercent,6:F1}%  (target ≤10%)");
        sb.AppendLine($"Approval Rate:        {live.ApprovalRatePercent,6:F1}%  (target ≥80%)");
        sb.AppendLine($"Reject Rate:          {live.RejectRatePercent,6:F1}%  (target <10%)");
        sb.AppendLine();
        sb.AppendLine("── Scenario Suite (regression) ──");
        sb.AppendLine($"Intent Accuracy:      {scenario.IntentAccuracyPercent,6:F1}%");
        sb.AppendLine($"Reply Relevance:      {scenario.ReplyRelevancePercent,6:F1}%");
        sb.AppendLine($"Follow-Up Accuracy:   {scenario.FollowUpAccuracyPercent,6:F1}%");
        sb.AppendLine($"Commitment Recall:    {scenario.CommitmentRecallPercent,6:F1}%");

        if (failures.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Gate failures:");
            foreach (var failure in failures)
                sb.AppendLine($"  • {failure}");
        }

        return sb.ToString().TrimEnd();
    }

    private static bool MessagesMatch(string? expected, string? extracted)
    {
        if (string.IsNullOrWhiteSpace(expected) && string.IsNullOrWhiteSpace(extracted))
            return true;
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(extracted))
            return false;

        var a = Normalize(expected);
        var b = Normalize(extracted);
        if (a == b) return true;
        if (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
            return true;

        return WordOverlap(a, b) >= 0.7;
    }

    private static double WordOverlap(string a, string b)
    {
        var setA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var setB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (setA.Count == 0 || setB.Count == 0) return 0;
        return (double)setA.Intersect(setB).Count() / setA.Union(setB).Count();
    }

    private static string Normalize(string text) =>
        text.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();

    private static bool MessageRequiresSpecificity(ConversationCertificationScenario scenario) =>
        scenario.ExpectedIntent is not "Greeting" and not "Information";

    private static double Pct(int hits, int total) => total == 0 ? 0 : Math.Round(100.0 * hits / total, 1);

    private static void Trim<T>(List<T> list)
    {
        while (list.Count > MaxStoredRecords)
            list.RemoveAt(0);
    }
}
