namespace WinSpark.Domain.Models.Connectors;

public static class ConnectorCapabilities
{
    public const string Detect = "detect";
    public const string Read = "read";
    public const string Input = "input";
    public const string Write = "write";
    public const string Send = "send";
    public const string Verify = "verify";
}

public sealed class CapabilityEvidence
{
    public string Capability { get; init; } = string.Empty;
    public bool ClaimedSuccess { get; init; }
    public bool ProvenSuccess { get; init; }
    public string EvidenceSummary { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();

    public static CapabilityEvidence Fail(string capability, string reason) => new()
    {
        Capability = capability,
        ClaimedSuccess = false,
        ProvenSuccess = false,
        EvidenceSummary = reason
    };
}

public sealed class CapabilityReliabilityScores
{
    public double DetectReliability { get; init; }
    public double ReadReliability { get; init; }
    public double InputReliability { get; init; }
    public double WriteReliability { get; init; }
    public double SendReliability { get; init; }
    public double VerifyReliability { get; init; }
    public int SampleCount { get; init; }

    public string FormatLine() =>
        $"Detect {DetectReliability:F0}% | Read {ReadReliability:F0}% | Input {InputReliability:F0}% | " +
        $"Write {WriteReliability:F0}% | Send {SendReliability:F0}% | Verify {VerifyReliability:F0}%";
}

public sealed class ReliabilityAuditReport
{
    public int TotalRuns { get; init; }
    public int ClaimedSuccesses { get; init; }
    public int ProvenSuccesses { get; init; }
    public int VerifiedSends { get; init; }
    public int FailedSends { get; init; }
    public int FalsePositives { get; init; }
    public int FalseNegatives { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed class ManualValidationChecklist
{
    public bool MessageRead { get; init; }
    public bool InputFound { get; init; }
    public bool TextInserted { get; init; }
    public bool MessageSent { get; init; }
    public bool VerificationPassed { get; init; }
}

public sealed class ManualValidationComparison
{
    public string SessionId { get; init; } = string.Empty;
    public string? RunId { get; init; }
    public ManualValidationChecklist Operator { get; init; } = new();
    public ManualValidationChecklist System { get; init; } = new();
    public IReadOnlyList<string> Discrepancies { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
}
