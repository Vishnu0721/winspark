using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Models.AI;

public sealed class ApplicationIntelligence
{
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string ApplicationType { get; init; } = string.Empty;
    public string BusinessPurpose { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string? AiReasoning { get; init; }
    public bool UsedAiProvider { get; init; }
    public IReadOnlyList<DraftAutomationRule> SuggestedAutomations { get; init; } = [];
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}
