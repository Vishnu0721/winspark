using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Models.Agents;

public sealed class ApplicationAgentContext
{
    public string AgentId { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
    public string Summary { get; init; } = string.Empty;
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class AgentRecommendation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string AgentId { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public bool RequiresUserApproval { get; init; } = true;
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class RuleTemplate
{
    public string TemplateId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public DraftAutomationRule DraftRule { get; init; } = new();
}

public sealed class DetectedWorkflow
{
    public string WorkflowId { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<string> Steps { get; init; } = [];
    public int OccurrenceCount { get; init; }
    public double Confidence { get; init; }
    public DateTime LastDetectedAtUtc { get; init; } = DateTime.UtcNow;
    public string? SuggestedAutomationJson { get; init; }
}

public sealed class ApplicationAgentHealthStatus
{
    public string AgentId { get; init; } = string.Empty;
    public bool IsHealthy { get; init; }
    public bool IsInstalled { get; init; } = true;
    public string Message { get; init; } = string.Empty;
    public DateTime CheckedAtUtc { get; init; } = DateTime.UtcNow;
    public TimeSpan? Latency { get; init; }
}

public sealed class AgentPackageMetadata
{
    public string PackageId { get; init; } = string.Empty;
    public string AgentId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Version { get; init; } = "1.0.0";
    public string Author { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<string> SupportedProcessNames { get; init; } = [];
    public DateTime InstalledAtUtc { get; init; } = DateTime.UtcNow;
    public bool IsBuiltIn { get; init; }
}

public sealed class ProductivityAnalysis
{
    public double ProductivityScore { get; init; }
    public int ApplicationSwitchCount { get; init; }
    public int RepetitiveActionCount { get; init; }
    public TimeSpan EstimatedIdleTime { get; init; }
    public int InterruptionCount { get; init; }
    public IReadOnlyList<AgentRecommendation> Recommendations { get; init; } = [];
    public DateTime AnalyzedAtUtc { get; init; } = DateTime.UtcNow;
}
