namespace WinSpark.Domain.Interfaces.AI;

public interface IAutomationFeedbackService
{
    Task RecordRuleAcceptedAsync(long ruleId, string ruleName, CancellationToken cancellationToken = default);
    Task RecordRuleRejectedAsync(string ruleName, string reason, CancellationToken cancellationToken = default);
    Task RecordAutomationOutcomeAsync(string executionId, bool success, string summary, CancellationToken cancellationToken = default);
    Task<string> BuildFeedbackContextAsync(CancellationToken cancellationToken = default);
}
