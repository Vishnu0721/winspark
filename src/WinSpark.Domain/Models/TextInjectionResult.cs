namespace WinSpark.Domain.Models;

public sealed class TextInjectionResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public string? AppliedText { get; init; }

    public static TextInjectionResult Succeeded(string? appliedText = null) => new()
    {
        Success = true,
        AppliedText = appliedText
    };

    public static TextInjectionResult Failed(string error) => new()
    {
        Success = false,
        ErrorMessage = error
    };
}
