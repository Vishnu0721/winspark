namespace WinSpark.Domain.Entities;

public sealed class ApplicationEntity
{
    public long Id { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
}
