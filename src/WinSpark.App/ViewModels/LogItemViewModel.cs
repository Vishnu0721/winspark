using WinSpark.Domain.Entities;

namespace WinSpark.App.ViewModels;

public sealed class LogItemViewModel
{
    public long Id { get; }
    public string Level { get; }
    public string Message { get; }
    public string Source { get; }
    public string? Exception { get; }
    public DateTime TimestampUtc { get; }

    public string TimeDisplay => TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
    public string Display => $"[{Level}] {Message}";

    public LogItemViewModel(LogEntity entity)
    {
        Id = entity.Id;
        Level = entity.Level;
        Message = entity.Message;
        Source = entity.Source;
        Exception = entity.Exception;
        TimestampUtc = entity.TimestampUtc;
    }
}
