namespace WinSpark.Domain.Entities;

public sealed class MessageTrackingEntity
{
    public long Id { get; set; }
    public string TrackingId { get; set; } = Guid.NewGuid().ToString("N");
    public string ExecutionId { get; set; } = string.Empty;
    public string? RunId { get; set; }
    public string MessageText { get; set; } = string.Empty;
    public string ChatFingerprintJson { get; set; } = "{}";
    public string SendMethod { get; set; } = string.Empty;
    public DateTime? SentUtc { get; set; }
    public DateTime? VerifiedUtc { get; set; }
    public double VerificationConfidence { get; set; }
    public bool ProvenSend { get; set; }
    public bool ProvenVerify { get; set; }
    public string EvidenceJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
