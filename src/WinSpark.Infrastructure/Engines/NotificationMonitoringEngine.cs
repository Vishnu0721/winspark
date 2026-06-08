using System.Collections.Concurrent;
using System.Xml;
using Microsoft.Extensions.Logging;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.Engines;

public sealed class NotificationMonitoringEngine : INotificationMonitoringEngine, IDisposable
{
    private readonly INotificationRepository _notificationRepository;
    private readonly IEventBus _eventBus;
    private readonly ILogger<NotificationMonitoringEngine> _logger;

    private readonly ConcurrentQueue<NotificationEntity> _recent = new();
    private readonly HashSet<string> _seenIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _seenIdOrder = new();
    private readonly object _seenLock = new();

    private CancellationTokenSource? _cts;
    private Task? _pollLoop;
    private bool _isRunning;
    private UserNotificationListener? _listener;

    public event EventHandler<NotificationEntity>? NotificationReceived;

    public bool IsRunning => _isRunning;

    public IReadOnlyList<NotificationEntity> RecentNotifications
    {
        get { return _recent.ToArray().Reverse().ToList(); }
    }

    public NotificationMonitoringEngine(
        INotificationRepository notificationRepository,
        IEventBus eventBus,
        ILogger<NotificationMonitoringEngine> logger)
    {
        _notificationRepository = notificationRepository;
        _eventBus = eventBus;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_isRunning)
            return Task.CompletedTask;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _isRunning = true;
        _pollLoop = RunPollLoopAsync(_cts.Token);
        _logger.LogInformation("Notification Monitoring Engine started");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!_isRunning)
            return;

        _isRunning = false;
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
            _cts = null;
        }

        if (_pollLoop is not null)
        {
            try { await _pollLoop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        _logger.LogInformation("Notification Monitoring Engine stopped");
    }

    public async Task<IReadOnlyList<NotificationEntity>> GetRecentNotificationsAsync(int count = 100, CancellationToken cancellationToken = default)
        => await _notificationRepository.GetRecentAsync(count, cancellationToken).ConfigureAwait(false);

    private async Task RunPollLoopAsync(CancellationToken cancellationToken)
    {
        await InitializeListenerAsync().ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollNotificationsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Notification poll cycle failed");
            }

            try
            {
                await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task InitializeListenerAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var access = await _listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                _logger.LogWarning("Notification access not granted: {Access}. Enable in Windows Settings > Notifications.", access);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to initialize UserNotificationListener");
        }
    }

    private async Task PollNotificationsAsync(CancellationToken cancellationToken)
    {
        if (_listener is null)
            return;

        var notifications = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        foreach (var userNotification in notifications)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var id = userNotification.Id.ToString();
            if (string.IsNullOrEmpty(id))
                continue;

            if (!TryMarkSeen(id))
                continue;

            if (await _notificationRepository.ExistsAsync(id, cancellationToken).ConfigureAwait(false))
                continue;

            var appName = "Unknown";
            try { appName = userNotification.AppInfo?.DisplayInfo?.DisplayName ?? "Unknown"; } catch { }

            var texts = ExtractNotificationTexts(userNotification);
            var title = texts.FirstOrDefault() ?? string.Empty;
            var message = texts.Skip(1).FirstOrDefault() ?? string.Empty;

            var entity = new NotificationEntity
            {
                ApplicationName = appName,
                Title = title,
                Message = message,
                AppUserModelId = userNotification.AppInfo?.AppUserModelId ?? string.Empty,
                NotificationId = id,
                ReceivedAtUtc = DateTime.UtcNow
            };

            try
            {
                entity.Id = await _notificationRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist notification {NotificationId}", id);
                continue;
            }

            _recent.Enqueue(entity);
            while (_recent.Count > WinSparkConstants.RecentEventsCapacity)
                _recent.TryDequeue(out _);

            NotificationReceived?.Invoke(this, entity);

            await _eventBus.PublishAsync(new BusEvent
            {
                Category = BusEventCategory.Notification,
                EventType = BusEventTypes.NotificationReceived,
                Payload = entity,
                Source = "NotificationMonitoringEngine",
                OccurredAtUtc = entity.ReceivedAtUtc
            }, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Notification captured from {App}: {Title}", appName, title);
        }
    }

    private bool TryMarkSeen(string id)
    {
        lock (_seenLock)
        {
            if (_seenIds.Contains(id))
                return false;

            _seenIds.Add(id);
            _seenIdOrder.Enqueue(id);

            while (_seenIdOrder.Count > WinSparkConstants.MaxSeenNotificationIds)
            {
                var oldest = _seenIdOrder.Dequeue();
                _seenIds.Remove(oldest);
            }

            return true;
        }
    }

    private static List<string> ExtractNotificationTexts(UserNotification? userNotification)
    {
        var texts = new List<string>();
        if (userNotification is null)
            return texts;

        try
        {
            var xml = TryGetNotificationXml(userNotification.Notification);
            if (!string.IsNullOrWhiteSpace(xml))
            {
                var doc = new XmlDocument();
                doc.LoadXml(xml);
                var textNodes = doc.GetElementsByTagName("text");
                foreach (XmlNode node in textNodes)
                {
                    if (!string.IsNullOrWhiteSpace(node.InnerText))
                        texts.Add(node.InnerText);
                }
            }
        }
        catch
        {
            // Some notification payloads use non-standard bindings.
        }

        if (texts.Count == 0)
        {
            var appName = userNotification.AppInfo?.DisplayInfo?.DisplayName;
            if (!string.IsNullOrWhiteSpace(appName))
                texts.Add(appName);
        }

        return texts;
    }

    private static string? TryGetNotificationXml(object? notification)
    {
        if (notification is null)
            return null;

        var content = notification.GetType().GetProperty("Content")?.GetValue(notification);
        if (content is null)
            return null;

        return content.GetType().GetMethod("GetXml")?.Invoke(content, null) as string;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
