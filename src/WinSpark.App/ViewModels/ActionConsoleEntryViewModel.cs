namespace WinSpark.App.ViewModels;

public sealed class ActionConsoleEntryViewModel
{
    public DateTime Timestamp { get; init; }
    public string Action { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;

    public string TimeDisplay => Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
    public string ResultDisplay => Success ? "OK" : "FAIL";
}
