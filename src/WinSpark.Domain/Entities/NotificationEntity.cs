namespace WinSpark.Domain.Entities;

public sealed class NotificationEntity
{
    public long Id { get; set; }
    public string ApplicationName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string AppUserModelId { get; set; } = string.Empty;
    public string NotificationId { get; set; } = string.Empty;
    public DateTime ReceivedAtUtc { get; set; }
}
