namespace WinSpark.Domain.Interfaces.AI;

public interface IAISafetyService
{
    bool IsAiEnabled { get; }
    bool AllowSensitiveDataInPrompts { get; }
    Task<(bool IsValid, string? Reason)> ValidatePromptAsync(string prompt, CancellationToken cancellationToken = default);
    string FilterSensitiveData(string input);
    Task LogAuditAsync(string action, string details, CancellationToken cancellationToken = default);
    Task<bool> RequestUserApprovalAsync(string actionDescription, CancellationToken cancellationToken = default);
}
