namespace WinSpark.Domain.Models.AI;

public sealed class GptConversationResult
{
    public bool Success { get; init; }
    public string Reply { get; init; } = string.Empty;
    public string FailureReason { get; init; } = string.Empty;
    public string CaptureStage { get; init; } = "SKIPPED";
    public string GptRequestStage { get; init; } = "SKIPPED";
    public string GptResponseStage { get; init; } = "SKIPPED";
    public string UiAssignmentStage { get; init; } = "SKIPPED";
    public int PromptLength { get; init; }
    public int ResponseLength { get; init; }
    public string ResponsePreview { get; init; } = string.Empty;
    public string ProviderId { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;

    public string ToSummaryLine() =>
        $"Capture: {CaptureStage} | GPT Request: {GptRequestStage} | GPT Response: {GptResponseStage} | UI Assignment: {UiAssignmentStage}" +
        (string.IsNullOrWhiteSpace(FailureReason) ? string.Empty : $" — {FailureReason}");
}
