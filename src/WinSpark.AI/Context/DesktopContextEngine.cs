using System.Text.Json;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Context;

public sealed class DesktopContextEngine : IDesktopContextEngine
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly INotificationMonitoringEngine _notificationEngine;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IApplicationNameFormatter _nameFormatter;
    private readonly IContextSnapshotRepository _snapshotRepository;
    private readonly IApplicationKnowledgeProfileService _profileService;

    public DesktopContextEngine(
        IWindowDiscoveryEngine discoveryEngine,
        IEventMonitoringEngine eventEngine,
        INotificationMonitoringEngine notificationEngine,
        IAuditTrailRepository auditTrailRepository,
        IApplicationNameFormatter nameFormatter,
        IContextSnapshotRepository snapshotRepository,
        IApplicationKnowledgeProfileService profileService)
    {
        _discoveryEngine = discoveryEngine;
        _eventEngine = eventEngine;
        _notificationEngine = notificationEngine;
        _auditTrailRepository = auditTrailRepository;
        _nameFormatter = nameFormatter;
        _snapshotRepository = snapshotRepository;
        _profileService = profileService;
    }

    public string AnalyzerId => "desktop-context-engine";

    public Task<DesktopContext> AnalyzeContextAsync(AutomationContext context, CancellationToken cancellationToken = default) =>
        BuildContextFromAutomationAsync(context, cancellationToken);

    public async Task<DesktopContext> BuildCurrentContextAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot ?? await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var events = await _eventEngine.GetRecentEventsAsync(20, cancellationToken).ConfigureAwait(false);
        var notifications = await _notificationEngine.GetRecentNotificationsAsync(10, cancellationToken).ConfigureAwait(false);
        var audit = await _auditTrailRepository.GetRecentAsync(10, cancellationToken).ConfigureAwait(false);

        return await BuildContextAsync(snapshot, events, notifications, audit, null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> SaveSnapshotAsync(DesktopContext context, CancellationToken cancellationToken = default)
    {
        var snapshotId = Guid.NewGuid().ToString("N");
        await _snapshotRepository.InsertAsync(new Domain.Entities.ContextSnapshotEntity
        {
            SnapshotId = snapshotId,
            ContextJson = JsonSerializer.Serialize(context),
            Summary = context.Summary,
            ActiveProcessName = context.ActiveProcessName,
            CapturedAtUtc = context.CapturedAtUtc
        }, cancellationToken).ConfigureAwait(false);

        return snapshotId;
    }

    private async Task<DesktopContext> BuildContextFromAutomationAsync(AutomationContext context, CancellationToken cancellationToken)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot ?? await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var events = await _eventEngine.GetRecentEventsAsync(20, cancellationToken).ConfigureAwait(false);
        var notifications = await _notificationEngine.GetRecentNotificationsAsync(10, cancellationToken).ConfigureAwait(false);
        var audit = await _auditTrailRepository.GetRecentAsync(10, cancellationToken).ConfigureAwait(false);
        return await BuildContextAsync(snapshot, events, notifications, audit, context, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DesktopContext> BuildContextAsync(
        WindowDiscoverySnapshot? snapshot,
        IReadOnlyList<Domain.Entities.EventEntity> events,
        IReadOnlyList<Domain.Entities.NotificationEntity> notifications,
        IReadOnlyList<Domain.Entities.AuditTrailEntity> audit,
        AutomationContext? automationContext,
        CancellationToken cancellationToken)
    {
        var windows = snapshot?.Windows ?? [];
        var activeWindow = windows.FirstOrDefault(w => w.IsActive) ?? automationContext?.Window;
        var processGroups = windows.GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();

        var applications = new List<ApplicationContextEntry>();
        foreach (var group in processGroups)
        {
            ApplicationKnowledgeProfile? profile = null;
            try
            {
                profile = await _profileService.GetProfileAsync(group.Key, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Skip profiles with legacy or malformed stored JSON.
            }

            applications.Add(new ApplicationContextEntry
            {
                ProcessName = group.Key,
                FriendlyName = _nameFormatter.FormatFriendlyName(group.Key, group.First().Title, group.First().ProcessId),
                WindowCount = group.Count(),
                Purpose = profile?.ApplicationPurpose ?? "Unknown"
            });
        }

        var windowEntries = windows.Select(w => new WindowContextEntry
        {
            ProcessName = w.ProcessName,
            Title = w.Title,
            IsActive = w.IsActive,
            Page = ExtractPage(w.Title)
        }).ToList();

        var eventEntries = events.Select(e => new EventContextEntry
        {
            EventType = e.EventType.ToString(),
            ProcessName = e.ProcessName,
            WindowTitle = e.WindowTitle,
            OccurredAtUtc = e.OccurredAtUtc
        }).ToList();

        var notificationEntries = notifications.Select(n => new NotificationContextEntry
        {
            ApplicationName = n.ApplicationName,
            Title = n.Title,
            Body = n.Message,
            ReceivedAtUtc = n.ReceivedAtUtc
        }).ToList();

        var automationHistory = audit.Select(a => $"{a.ExecutedAtUtc:HH:mm} {a.RuleName}: {a.Result}").ToList();

        var activeApp = activeWindow is not null
            ? _nameFormatter.FormatFriendlyName(activeWindow.ProcessName, activeWindow.Title, activeWindow.ProcessId)
            : string.Empty;

        var summary = BuildSummary(activeApp, activeWindow?.Title, windows.Count, events.Count);

        return new DesktopContext
        {
            CapturedAtUtc = DateTime.UtcNow,
            ActiveApplication = activeApp,
            ActiveWindowTitle = activeWindow?.Title ?? string.Empty,
            ActiveProcessName = activeWindow?.ProcessName ?? string.Empty,
            OpenWindowCount = windows.Count,
            RunningProcessCount = processGroups.Count,
            Applications = applications,
            Windows = windowEntries,
            RecentEvents = eventEntries,
            RecentNotifications = notificationEntries,
            NotableControls = [],
            AutomationHistory = automationHistory,
            Summary = summary
        };
    }

    private static string ExtractPage(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var parts = title.Split([" - ", " | ", " — "], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[0].Trim() : title;
    }

    private static string BuildSummary(string app, string? title, int windowCount, int eventCount) =>
        $"Active: {app} — {title ?? "No window"}. {windowCount} windows, {eventCount} recent events.";
}
