using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.App.Services;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowIntelligenceEngine _intelligenceEngine;
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly ILogRepository _logRepository;
    private readonly WindowPresentationMapper _presentationMapper;
    private readonly ILogger<MainViewModel> _logger;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _logRefreshTimer;
    private readonly SemaphoreSlim _logRefreshLock = new(1, 1);

    [ObservableProperty]
    private ApplicationGroupViewModel? _selectedApplication;

    [ObservableProperty]
    private WindowItemViewModel? _selectedWindow;

    [ObservableProperty]
    private string _statusMessage = "Initializing...";

    [ObservableProperty]
    private int _totalWindowCount;

    [ObservableProperty]
    private string _lastDiscoveryTime = "—";

    [ObservableProperty]
    private string _discoveryDuration = "—";

    [ObservableProperty]
    private bool _isAnalyzing;

    [ObservableProperty]
    private string _intelligenceStatus = "Select a window to analyze UI controls.";

    [ObservableProperty]
    private UiControlNodeViewModel? _rootControl;

    public ObservableCollection<UiControlNodeViewModel> ControlTree { get; } = [];

    public ObservableCollection<ApplicationGroupViewModel> Applications { get; } = [];
    public ObservableCollection<WindowItemViewModel> SelectedApplicationWindows { get; } = [];
    public ObservableCollection<EventItemViewModel> Events { get; } = [];
    public ObservableCollection<LogItemViewModel> Logs { get; } = [];

    public MainViewModel(
        IWindowDiscoveryEngine discoveryEngine,
        IWindowIntelligenceEngine intelligenceEngine,
        IEventMonitoringEngine eventEngine,
        ILogRepository logRepository,
        IRuleEngine ruleEngine,
        IAutomationComponentRegistry componentRegistry,
        INotificationMonitoringEngine notificationEngine,
        IApplicationProfilingService profilingService,
        IWindowActionService windowActionService,
        ITextInjectionEngine textInjectionEngine,
        IAuditTrailRepository auditTrailRepository,
        WindowPresentationMapper presentationMapper,
        IAutomationSafetyPolicy safetyPolicy,
        IRetentionService retentionService,
        AutomationComponentCatalog componentCatalog,
        PluginRuleCatalogService pluginRuleCatalog,
        IAIGateway aiGateway,
        IAISafetyService aiSafetyService,
        IDesktopContextEngine contextEngine,
        IIntentProcessor intentProcessor,
        IRecommendationEngine recommendationEngine,
        IEventAnalysisEngine eventAnalysisEngine,
        IAIProviderRepository aiProviderRepository,
        ISettingsRepository settingsRepository,
        IIntentHistoryRepository intentHistoryRepository,
        IApplicationAgentManager agentManager,
        IAgentHealthMonitoring agentHealthMonitoring,
        IWorkflowDetectionEngine workflowEngine,
        IRuleTemplateLibrary ruleTemplateLibrary,
        IAgentRegistry agentRegistry,
        ICommunicationAgentManager communicationManager,
        IConversationAnalysisEngine conversationEngine,
        IMeetingAnalysisEngine meetingEngine,
        IActionItemEngine actionItemEngine,
        IConversationSummaryRepository summaryRepository,
        IMeetingInsightRepository meetingInsightRepository,
        IActionItemRepository actionItemRepository,
        ILogger<MainViewModel> logger)
    {
        _discoveryEngine = discoveryEngine;
        _intelligenceEngine = intelligenceEngine;
        _eventEngine = eventEngine;
        _logRepository = logRepository;
        _presentationMapper = presentationMapper;
        _logger = logger;
        _dispatcher = Application.Current.Dispatcher;

        InitializeAutomation(ruleEngine, componentRegistry, notificationEngine, profilingService,
            windowActionService, textInjectionEngine, auditTrailRepository, componentCatalog, pluginRuleCatalog);
        InitializeSafety(safetyPolicy, retentionService, componentCatalog);
        InitializeAi(aiGateway, aiSafetyService, contextEngine, intentProcessor, recommendationEngine,
            eventAnalysisEngine, aiProviderRepository, settingsRepository, intentHistoryRepository);
        InitializeAgents(agentManager, agentHealthMonitoring, workflowEngine, ruleTemplateLibrary, agentRegistry, aiSafetyService);
        InitializeCommunications(communicationManager, conversationEngine, meetingEngine, actionItemEngine,
            summaryRepository, meetingInsightRepository, actionItemRepository, aiSafetyService);
        InitializeApplicationIntelligence(agentManager, communicationManager, workflowEngine, settingsRepository);

        _discoveryEngine.SnapshotUpdated += OnSnapshotUpdated;
        _eventEngine.EventDetected += OnEventDetected;

        _logRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _logRefreshTimer.Tick += async (_, _) => await RefreshLogsAsync();
        _logRefreshTimer.Start();

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            var existingEvents = await _eventEngine.GetRecentEventsAsync(100).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                foreach (var evt in existingEvents.OrderBy(e => e.OccurredAtUtc))
                    Events.Insert(0, new EventItemViewModel(evt));
            });

            await RefreshLogsAsync().ConfigureAwait(false);
            await InitializeAutomationAsync().ConfigureAwait(false);
            await InitializeSafetyAsync().ConfigureAwait(false);
            await InitializeAiAsync().ConfigureAwait(false);
            await InitializeAgentsAsync().ConfigureAwait(false);
            await InitializeCommunicationsAsync().ConfigureAwait(false);
            await InitializeApplicationIntelligenceAsync().ConfigureAwait(false);

            if (_discoveryEngine.CurrentSnapshot is not null)
                OnSnapshotUpdated(this, _discoveryEngine.CurrentSnapshot);

            await _dispatcher.InvokeAsync(() => StatusMessage = "Monitoring active windows");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize main view model");
            await _dispatcher.InvokeAsync(() => StatusMessage = "Initialization error");
        }
    }

    private void OnSnapshotUpdated(object? sender, WindowDiscoverySnapshot snapshot)
    {
        _dispatcher.InvokeAsync(() => UpdateApplications(snapshot));
    }

    private void UpdateApplications(WindowDiscoverySnapshot snapshot)
    {
        var groups = snapshot.Windows
            .GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return _presentationMapper.ToGroupViewModel(first.FriendlyName, first.ProcessName, g.ToList());
            })
            .OrderBy(g => g.FriendlyName)
            .ToList();

        Applications.Clear();
        foreach (var group in groups)
            Applications.Add(group);

        TotalWindowCount = snapshot.Windows.Count;
        LastDiscoveryTime = snapshot.CapturedAtUtc.ToLocalTime().ToString("HH:mm:ss");
        DiscoveryDuration = $"{snapshot.DiscoveryDuration.TotalMilliseconds:F0} ms";
        StatusMessage = $"Monitoring {TotalWindowCount} windows across {Applications.Count} applications";

        if (SelectedApplication is not null)
        {
            var updated = Applications.FirstOrDefault(a =>
                string.Equals(a.ProcessName, SelectedApplication.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (updated is not null)
            {
                SelectedApplication = updated;
                RefreshSelectedWindows();
            }
        }
    }

    partial void OnSelectedApplicationChanged(ApplicationGroupViewModel? value)
    {
        RefreshSelectedWindows();
        SelectedWindow = SelectedApplicationWindows.FirstOrDefault(w => w.IsActive)
                         ?? SelectedApplicationWindows.FirstOrDefault();
        _ = LoadProfileForSelectedAppAsync();
        _ = RefreshApplicationIntelligenceAsync();
    }

    partial void OnSelectedWindowChanged(WindowItemViewModel? value)
    {
        if (value is not null)
            _ = AnalyzeSelectedWindowAsync();
        else
        {
            RootControl = null;
            ControlTree.Clear();
            IntelligenceStatus = "Select a window to analyze UI controls.";
        }
    }

    private void RefreshSelectedWindows()
    {
        SelectedApplicationWindows.Clear();
        if (SelectedApplication is null)
            return;

        foreach (var window in SelectedApplication.Windows)
            SelectedApplicationWindows.Add(window);
    }

    [RelayCommand]
    private async Task AnalyzeSelectedWindowAsync()
    {
        if (SelectedWindow is null || IsAnalyzing)
            return;

        await _dispatcher.InvokeAsync(() =>
        {
            IsAnalyzing = true;
            IntelligenceStatus = "Analyzing UI controls (read-only)...";
        });

        try
        {
            var windowInfo = new WindowInfo
            {
                Handle = SelectedWindow.Handle,
                Title = SelectedWindow.Title,
                ProcessName = SelectedWindow.ProcessName,
                FriendlyName = SelectedWindow.FriendlyName,
                ProcessId = SelectedWindow.ProcessId,
                ExecutablePath = SelectedWindow.ExecutablePath,
                MemoryBytes = SelectedWindow.MemoryBytes,
                CpuPercent = SelectedWindow.CpuPercent,
                StartTimeUtc = SelectedWindow.StartTimeUtc,
                WindowState = SelectedWindow.WindowState,
                IsActive = SelectedWindow.IsActive
            };

            var result = await _intelligenceEngine.AnalyzeWindowAsync(windowInfo).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                if (!result.IsSuccess)
                {
                    RootControl = null;
                    ControlTree.Clear();
                    IntelligenceStatus = $"Analysis failed: {result.ErrorMessage}";
                    return;
                }

                RootControl = result.RootControl is not null
                    ? new UiControlNodeViewModel(result.RootControl)
                    : null;

                ControlTree.Clear();
                if (RootControl is not null)
                    ControlTree.Add(RootControl);

                IntelligenceStatus = $"Analyzed in {result.AnalysisDuration.TotalMilliseconds:F0} ms — read-only mode";
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UI analysis failed");
            await _dispatcher.InvokeAsync(() => IntelligenceStatus = $"Analysis error: {ex.Message}");
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsAnalyzing = false);
        }
    }

    [RelayCommand]
    private async Task RefreshLogsAsync()
    {
        if (!await _logRefreshLock.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            var logs = await _logRepository.GetRecentAsync(200).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                Logs.Clear();
                foreach (var log in logs)
                    Logs.Add(new LogItemViewModel(log));
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh logs");
        }
        finally
        {
            _logRefreshLock.Release();
        }
    }

    private void OnEventDetected(object? sender, Domain.Entities.EventEntity evt)
    {
        _dispatcher.InvokeAsync(() =>
        {
            Events.Insert(0, new EventItemViewModel(evt));
            while (Events.Count > 500)
                Events.RemoveAt(Events.Count - 1);
        });
    }

    public void Dispose()
    {
        _discoveryEngine.SnapshotUpdated -= OnSnapshotUpdated;
        _eventEngine.EventDetected -= OnEventDetected;
        _ruleEngine.RuleExecuted -= OnRuleExecuted;
        _notificationEngine.NotificationReceived -= OnNotificationReceived;
        _logRefreshTimer.Stop();
        _logRefreshLock.Dispose();
    }
}
