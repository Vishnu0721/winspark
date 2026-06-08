namespace WinSpark.Domain.Interfaces.Services;

public interface IRetentionService
{
    int RetentionDays { get; }
    Task ApplyRetentionAsync(CancellationToken cancellationToken = default);
    Task SetRetentionDaysAsync(int days, CancellationToken cancellationToken = default);
}
