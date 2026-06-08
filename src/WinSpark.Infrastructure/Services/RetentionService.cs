using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Services;

public sealed class RetentionService : IRetentionService
{
    private readonly ISettingsRepository _settings;
    private readonly ILogRepository _logs;
    private readonly IEventRepository _events;
    private readonly INotificationRepository _notifications;
    private readonly IAuditTrailRepository _auditTrail;
    private readonly IApplicationSnapshotRepository _snapshots;
    private readonly ILogger<RetentionService> _logger;

    public RetentionService(
        ISettingsRepository settings,
        ILogRepository logs,
        IEventRepository events,
        INotificationRepository notifications,
        IAuditTrailRepository auditTrail,
        IApplicationSnapshotRepository snapshots,
        ILogger<RetentionService> logger)
    {
        _settings = settings;
        _logs = logs;
        _events = events;
        _notifications = notifications;
        _auditTrail = auditTrail;
        _snapshots = snapshots;
        _logger = logger;
    }

    public int RetentionDays { get; private set; } = WinSparkConstants.DefaultRetentionDays;

    public async Task SetRetentionDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        if (days < 1) days = 1;
        if (days > 365) days = 365;
        RetentionDays = days;
        await _settings.SetValueAsync(WinSparkConstants.SettingsRetentionDays, days.ToString(), cancellationToken).ConfigureAwait(false);
    }

    public async Task ApplyRetentionAsync(CancellationToken cancellationToken = default)
    {
        var daysSetting = await _settings.GetValueAsync(WinSparkConstants.SettingsRetentionDays, cancellationToken).ConfigureAwait(false);
        if (int.TryParse(daysSetting, out var days))
            RetentionDays = days;

        var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
        _logger.LogInformation("Applying data retention older than {Cutoff:u} ({Days} days)", cutoff, RetentionDays);

        if (_logs is IRetentionCapableRepository logRetention)
            await logRetention.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        if (_events is IRetentionCapableRepository eventRetention)
            await eventRetention.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        if (_notifications is IRetentionCapableRepository notificationRetention)
            await notificationRetention.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        if (_auditTrail is IRetentionCapableRepository auditRetention)
            await auditRetention.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        if (_snapshots is IRetentionCapableRepository snapshotRetention)
            await snapshotRetention.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Data retention completed");
    }
}

public interface IRetentionCapableRepository
{
    Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
}
