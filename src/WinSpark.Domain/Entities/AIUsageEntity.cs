namespace WinSpark.Domain.Entities;

public sealed class AIUsageEntity
{
    public long Id { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
