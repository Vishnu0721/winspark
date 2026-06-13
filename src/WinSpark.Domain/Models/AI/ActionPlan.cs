namespace WinSpark.Domain.Models.AI;

public sealed class ActionPlan
{
    public string PlanId { get; init; } = Guid.NewGuid().ToString("N");
    public string Intent { get; init; } = string.Empty;
    public string Trigger { get; init; } = string.Empty;
    public IReadOnlyList<string> Conditions { get; init; } = [];
    public IReadOnlyList<ActionPlanStep> Actions { get; init; } = [];
    public IReadOnlyList<ActionPlanVerificationStep> VerificationSteps { get; init; } = [];
    public string Reasoning { get; init; } = string.Empty;
    public double Confidence { get; init; }
}

public sealed class ActionPlanStep
{
    public string StepId { get; init; } = Guid.NewGuid().ToString("N");
    public string ActionType { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ConnectorId { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();
}

public sealed class ActionPlanVerificationStep
{
    public string StepId { get; init; } = Guid.NewGuid().ToString("N");
    public string Description { get; init; } = string.Empty;
    public string ConnectorId { get; init; } = string.Empty;
    public string VerificationType { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();
}
