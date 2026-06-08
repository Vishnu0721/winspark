using WinSpark.Domain.Entities;

namespace WinSpark.App.ViewModels;

public sealed class NotificationItemViewModel
{
    public long Id { get; }
    public string ApplicationName { get; }
    public string Title { get; }
    public string Message { get; }
    public DateTime ReceivedAtUtc { get; }

    public string TimeDisplay => ReceivedAtUtc.ToLocalTime().ToString("HH:mm:ss");
    public string Summary => string.IsNullOrWhiteSpace(Message) ? Title : $"{Title}: {Message}";

    public NotificationItemViewModel(NotificationEntity entity)
    {
        Id = entity.Id;
        ApplicationName = entity.ApplicationName;
        Title = entity.Title;
        Message = entity.Message;
        ReceivedAtUtc = entity.ReceivedAtUtc;
    }
}
