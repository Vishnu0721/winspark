namespace WinSpark.Domain.Models;

public sealed class WindowActionResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }

    public static WindowActionResult Succeeded() => new() { Success = true };
    public static WindowActionResult Failed(string error) => new() { Success = false, ErrorMessage = error };
}
