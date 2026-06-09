namespace WinSpark.Domain.Models.Agents;

[Flags]
public enum AgentCapabilityFlags
{
    None = 0,
    ApplicationDetection = 1,
    ContextExtraction = 2,
    Recommendations = 4,
    SuggestedAutomations = 8,
    RuleTemplates = 16,
    WorkflowDetection = 32,
    HealthMonitoring = 64,
    MessageAwareness = 128,
    EmailAwareness = 256,
    MeetingAwareness = 512,
    ConversationAnalysis = 1024,
    DraftResponses = 2048
}

public sealed class AgentCapabilities
{
    public AgentCapabilityFlags Flags { get; init; }
    public IReadOnlyList<string> Features { get; init; } = [];

    public bool Has(AgentCapabilityFlags flag) => Flags.HasFlag(flag);
}
