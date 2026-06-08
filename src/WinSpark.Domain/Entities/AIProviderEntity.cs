namespace WinSpark.Domain.Entities;

public sealed class AIProviderEntity
{
    public long Id { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ProviderKind { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public bool IsPrimary { get; set; }
    public string ApiKeyEncrypted { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string DefaultModel { get; set; } = string.Empty;
    public int Priority { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
