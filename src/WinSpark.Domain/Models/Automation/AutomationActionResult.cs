using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models.Automation;

public sealed class AutomationActionResult
{
    public bool Success { get; init; }
    public AuditResultKind Result { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();

    public static AutomationActionResult Succeeded(string message = "") => new()
    {
        Success = true,
        Result = AuditResultKind.Success,
        Message = message
    };

    public static AutomationActionResult Failed(string error) => new()
    {
        Success = false,
        Result = AuditResultKind.Failure,
        ErrorMessage = error,
        Message = error
    };
}
