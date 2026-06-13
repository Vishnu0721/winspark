using System.Text;
using System.Text.Json;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.AI.Services;

public sealed class AutomationFeedbackService : IAutomationFeedbackService
{
    private readonly IAutomationFeedbackRepository _feedbackRepository;
    private readonly IAIMemoryService _memoryService;

    public AutomationFeedbackService(IAutomationFeedbackRepository feedbackRepository, IAIMemoryService memoryService)
    {
        _feedbackRepository = feedbackRepository;
        _memoryService = memoryService;
    }

    public async Task RecordRuleAcceptedAsync(long ruleId, string ruleName, CancellationToken cancellationToken = default)
    {
        await InsertAsync(AutomationFeedbackType.RuleAccepted, ruleId.ToString(), $"Rule accepted: {ruleName}", cancellationToken).ConfigureAwait(false);
        await _memoryService.SaveMemoryAsync(AIMemoryKind.Recommendation, $"rule_accepted_{ruleId}",
            JsonSerializer.Serialize(new { ruleId, ruleName, acceptedAt = DateTime.UtcNow }),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordRuleRejectedAsync(string ruleName, string reason, CancellationToken cancellationToken = default)
    {
        await InsertAsync(AutomationFeedbackType.RuleRejected, ruleName, $"Rule rejected: {ruleName} — {reason}", cancellationToken).ConfigureAwait(false);
        await _memoryService.SaveMemoryAsync(AIMemoryKind.Recommendation, $"rule_rejected_{ruleName}",
            JsonSerializer.Serialize(new { ruleName, reason, rejectedAt = DateTime.UtcNow }),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordAutomationOutcomeAsync(string executionId, bool success, string summary, CancellationToken cancellationToken = default)
    {
        var type = success ? AutomationFeedbackType.AutomationSuccess : AutomationFeedbackType.AutomationFailed;
        await InsertAsync(type, executionId, summary, cancellationToken).ConfigureAwait(false);
        await _memoryService.SaveMemoryAsync(AIMemoryKind.Recommendation, $"automation_{executionId}",
            JsonSerializer.Serialize(new { executionId, success, summary, recordedAt = DateTime.UtcNow }),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> BuildFeedbackContextAsync(CancellationToken cancellationToken = default)
    {
        var recent = await _feedbackRepository.GetRecentAsync(30, cancellationToken).ConfigureAwait(false);
        if (recent.Count == 0)
            return "No prior automation feedback recorded.";

        var sb = new StringBuilder();
        foreach (var item in recent)
            sb.AppendLine($"- [{item.FeedbackType}] {item.Summary}");
        return sb.ToString();
    }

    private Task InsertAsync(string type, string referenceId, string summary, CancellationToken cancellationToken) =>
        _feedbackRepository.InsertAsync(new AutomationFeedbackEntity
        {
            FeedbackType = type,
            ReferenceId = referenceId,
            Summary = summary,
            RecordedAtUtc = DateTime.UtcNow
        }, cancellationToken);
}
