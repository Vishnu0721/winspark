using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Automation;

namespace WinSpark.Domain.Interfaces.Services;

public interface IVerificationService
{
    Task<VerificationOutcome> VerifyExecutionAsync(
        AutomationExecutionEntity execution,
        AutomationExecutionSummary? summary,
        CancellationToken cancellationToken = default);
}

public sealed class VerificationOutcome
{
    public string Status { get; init; } = AutomationVerificationStatus.Unknown;
    public string Message { get; init; } = string.Empty;
    public int Level { get; init; }
    public double Confidence { get; init; }
    public bool IsVerified => Status == AutomationVerificationStatus.Verified;
}
