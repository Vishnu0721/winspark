namespace WinSpark.Domain.Entities;

public sealed class WhatsAppSelectorEntity
{
    public long Id { get; set; }
    public string SelectorId { get; set; } = Guid.NewGuid().ToString("N");
    public string Purpose { get; set; } = string.Empty;
    public string SelectorJson { get; set; } = "{}";
    public string WhatsAppVersion { get; set; } = "unknown";
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public double Confidence { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class WhatsAppDiagnosticEntity
{
    public long Id { get; set; }
    public string DiagnosticId { get; set; } = Guid.NewGuid().ToString("N");
    public string RunId { get; set; } = string.Empty;
    public string TestName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public string TreeSnapshotJson { get; set; } = "{}";
    public string FailurePoint { get; set; } = string.Empty;
    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class WhatsAppStrategyMetricEntity
{
    public long Id { get; set; }
    public string StrategyName { get; set; } = string.Empty;
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;
}
