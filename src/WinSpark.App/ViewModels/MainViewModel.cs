using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Toolkit.Uwp.Notifications;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.App.Services;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;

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
    private readonly SemaphoreSlim _appIntelRefreshLock = new(1, 1);
    private int _lastWhatsAppUnreadNotified;
    private string _lastWhatsAppMessagePreview = string.Empty;
    private CancellationTokenSource? _analyzeCts;
    private long _analyzeTargetHandle;
    private bool _suppressSelectionSideEffects;
    private string? _pinnedProcessName;
    private long? _pinnedWindowHandle;
    private DateTime _lastBackgroundIntelRefresh = DateTime.MinValue;
    private static readonly TimeSpan BackgroundIntelRefreshInterval = TimeSpan.FromSeconds(15);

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
        IDesktopContextService desktopContextService,
        IWorkflowAnalysisService workflowAnalysisService,
        IAiAutomationRecommendationService aiAutomationRecommendationService,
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
        IAutomationExecutionService automationExecutionService,
        IAutomationTimelineService automationTimelineService,
        IAutomationFeedbackService automationFeedbackService,
        IConnectorHealthService connectorHealthService,
        IActionPlanningService actionPlanningService,
        IApplicationConnectorRegistry connectorRegistry,
        IConnectorDiagnosticsService connectorDiagnosticsService,
        IUiSelectorEngine uiSelectorEngine,
        IConnectorValidationService connectorValidationService,
        IReliabilityMetricsService reliabilityMetricsService,
        IAutomationReplayService automationReplayService,
        IWhatsAppConnectorSandbox whatsAppConnectorSandbox,
        IWhatsAppConnectorAnalytics whatsAppConnectorAnalytics,
        IWhatsAppDiagnosticsRepository whatsAppDiagnosticsRepository,
        IReliabilityDashboardService reliabilityDashboardService,
        IUnifiedSelectorRepository unifiedSelectorRepository,
        IManualValidationService manualValidationService,
        IOcrDiagnosticsService ocrDiagnosticsService,
        ICertificationHarnessService certificationHarnessService,
        IConversationIntelligenceWorkflow conversationIntelligenceWorkflow,
        IConversationMemoryService conversationMemoryService,
        IConversationReplyAnalyticsService conversationReplyAnalyticsService,
        IReplyGenerationService replyGenerationService,
        IGptService gptService,
        IAiExecutionTraceService aiExecutionTraceService,
        IWhatsAppMonitorService whatsAppMonitorService,
        IWhatsAppSendService whatsAppSendService,
        ICommitmentTracker commitmentTracker,
        IConversationTopicTracker conversationTopicTracker,
        IConversationStateService conversationStateService,
        IConversationIntelligenceCertificationService conversationCertificationService,
        IWhatsAppConversationPipelineService whatsAppConversationPipeline,
        IWhatsAppConversationSessionService whatsAppConversationSession,
        IWhatsAppCaptureValidationService whatsAppCaptureValidationService,
        IWhatsAppSendValidationService whatsAppSendValidationService,
        IWhatsAppChatSwitcher whatsAppChatSwitcher,
        IWhatsAppSidebarScanner whatsAppSidebarScanner,
        IWhatsAppFetchRelayService whatsAppFetchRelayService,
        IWhatsAppGroupSender whatsAppGroupSender,
        IWhatsAppFetchApiClient whatsAppFetchApiClient,
        IWhatsAppMonitorActivityService whatsAppMonitorActivity,
        IBrowserObservationService browserObservationService,
        IAppWindowObservationService appWindowObservationService,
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
            eventAnalysisEngine, aiProviderRepository, settingsRepository, intentHistoryRepository,
            desktopContextService, workflowAnalysisService, aiAutomationRecommendationService);
        InitializeAgents(agentManager, agentHealthMonitoring, workflowEngine, ruleTemplateLibrary, agentRegistry, aiSafetyService);
        InitializeCommunications(communicationManager, conversationEngine, meetingEngine, actionItemEngine,
            summaryRepository, meetingInsightRepository, actionItemRepository, aiSafetyService);
        InitializeApplicationIntelligence(agentManager, communicationManager, workflowEngine, settingsRepository);
        InitializePhase6(automationExecutionService, automationTimelineService, automationFeedbackService,
            connectorHealthService, actionPlanningService, connectorRegistry);
        InitializePhase7(connectorDiagnosticsService, uiSelectorEngine, connectorValidationService,
            reliabilityMetricsService, automationReplayService);
        InitializePhase8(whatsAppConnectorSandbox, whatsAppConnectorAnalytics, whatsAppDiagnosticsRepository);
        InitializePhase9(reliabilityDashboardService, unifiedSelectorRepository);
        InitializePhase95(manualValidationService);
        InitializePhase96();
        InitializePhase9A(ocrDiagnosticsService);
        InitializePhase9C(certificationHarnessService);
        InitializePhase9D(conversationIntelligenceWorkflow, conversationMemoryService, conversationReplyAnalyticsService);
        InitializePhase9D2A(aiExecutionTraceService, replyGenerationService, gptService);
        InitializePhase9D2(whatsAppMonitorService, whatsAppSendService, commitmentTracker, conversationTopicTracker, conversationStateService);
        InitializePhase9D3(conversationCertificationService);
        InitializePhase9E(whatsAppConversationPipeline, whatsAppConversationSession, whatsAppCaptureValidationService, whatsAppSendValidationService);
        InitializeWhatsAppMonitoring(whatsAppChatSwitcher, whatsAppSidebarScanner);
        InitializeWhatsAppFetchWebhook(whatsAppFetchRelayService);
        InitializeWhatsAppMonitor(whatsAppGroupSender, whatsAppFetchApiClient, whatsAppMonitorActivity);
        InitializeBrowserObservation(browserObservationService);
        InitializeAppObservation(appWindowObservationService);
        InitializeAppearance(settingsRepository);
        InitializePassiveMonitoring();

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

    private bool _appearanceInitialized;

    public async Task EnsureAppearanceInitializedAsync()
    {
        if (_appearanceInitialized)
            return;

        await InitializeAppearanceAsync().ConfigureAwait(false);
        _appearanceInitialized = true;
    }

    private async Task InitializeAsync()
    {
        try
        {
            await EnsureAppearanceInitializedAsync().ConfigureAwait(false);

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
            await InitializePhase6Async().ConfigureAwait(false);
            await InitializePhase7Async().ConfigureAwait(false);
            await InitializePhase8Async().ConfigureAwait(false);
            await InitializePhase9Async().ConfigureAwait(false);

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
        _ = _dispatcher.InvokeAsync(() => UpdateApplications(snapshot));
    }

    private void UpdateApplications(WindowDiscoverySnapshot snapshot)
    {
        var grouped = snapshot.Windows
            .GroupBy(ResolveApplicationGroupKey, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var windows = g.ToList();
                var first = windows
                    .OrderByDescending(w => w.IsActive)
                    .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                    .First();
                var isWhatsApp = g.Key.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase);
                var processName = isWhatsApp ? "WhatsApp" : first.ProcessName;
                var friendlyName = isWhatsApp ? "WhatsApp" : first.FriendlyName;
                return _presentationMapper.ToGroupViewModel(friendlyName, processName, windows);
            })
            .OrderBy(g => g.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var incomingByProcess = grouped.ToDictionary(g => g.ProcessName, StringComparer.OrdinalIgnoreCase);
        var existingByProcess = Applications.ToDictionary(a => a.ProcessName, StringComparer.OrdinalIgnoreCase);

        _suppressSelectionSideEffects = true;
        try
        {
            for (var i = Applications.Count - 1; i >= 0; i--)
            {
                if (!incomingByProcess.ContainsKey(Applications[i].ProcessName))
                    Applications.RemoveAt(i);
            }

            foreach (var incoming in grouped)
            {
                if (existingByProcess.TryGetValue(incoming.ProcessName, out var existing))
                {
                    existing.UpdatePresentation(incoming.FriendlyName, incoming.Icon);
                    existing.SyncWindows(incoming.Windows.ToList());
                    existing.NotifyActiveStateChanged();
                }
                else
                {
                    Applications.Add(incoming);
                }
            }

            var ordered = grouped.Select(g => Applications.First(a =>
                string.Equals(a.ProcessName, g.ProcessName, StringComparison.OrdinalIgnoreCase))).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var currentIndex = Applications.IndexOf(ordered[i]);
                if (currentIndex >= 0 && currentIndex != i)
                {
                    Applications.Move(currentIndex, i);
                }
            }

            TotalWindowCount = snapshot.Windows.Count;
            LastDiscoveryTime = snapshot.CapturedAtUtc.ToLocalTime().ToString("HH:mm:ss");
            DiscoveryDuration = $"{snapshot.DiscoveryDuration.TotalMilliseconds:F0} ms";
            StatusMessage = $"Monitoring {TotalWindowCount} windows across {Applications.Count} applications";

            RestoreSelectionAfterSnapshot();
            SyncActiveWindowsList();
            FollowForegroundIfAllowed(snapshot);
            OnPropertyChanged(nameof(ShowSelectedWindowActiveIndicator));
            OnPropertyChanged(nameof(ObservationPanelSubtitle));
            ReconcileObservationTargetsAfterSnapshot();
            ReconcileAppObservationAfterSnapshot();
            if (SelectedAppIsBrowser)
                SyncBrowserWindowMetadata();
        if (SelectedAppIsObserved)
        {
            SyncAppWindowMetadata();
            ApplyAppTitleFromSelection();
        }
        }
        finally
        {
            _suppressSelectionSideEffects = false;
        }

        if (SelectedApplication is not null &&
            DateTime.UtcNow - _lastBackgroundIntelRefresh > BackgroundIntelRefreshInterval)
        {
            _lastBackgroundIntelRefresh = DateTime.UtcNow;
            _ = RunBackgroundIntelRefreshSafeAsync();
        }
    }

    private void RestoreSelectionAfterSnapshot()
    {
        if (string.IsNullOrEmpty(_pinnedProcessName))
            return;

        var app = Applications.FirstOrDefault(a =>
            string.Equals(a.ProcessName, _pinnedProcessName, StringComparison.OrdinalIgnoreCase));
        if (app is null)
            return;

        if (!ReferenceEquals(SelectedApplication, app))
            SelectedApplication = app;

        SyncSelectedWindowsList(app);

        if (_pinnedWindowHandle is long handle)
        {
            var window = ActiveWindows.FirstOrDefault(w => w.Handle == handle)
                         ?? SelectedApplicationWindows.FirstOrDefault(w => w.Handle == handle);
            if (window is not null && !ReferenceEquals(SelectedWindow, window))
            {
                _suppressSelectionSideEffects = true;
                try
                {
                    SelectedWindow = window;
                }
                finally
                {
                    _suppressSelectionSideEffects = false;
                }
            }
        }
    }

    partial void OnSelectedApplicationChanged(ApplicationGroupViewModel? value)
    {
        _pinnedProcessName = value?.ProcessName;
        if (_suppressSelectionSideEffects)
            return;

        if (value is null)
        {
            _pinnedWindowHandle = null;
            SelectedApplicationWindows.Clear();
            return;
        }

        SyncSelectedWindowsList(value);

        if (SelectedWindow is null ||
            !string.Equals(SelectedWindow.ProcessName, value.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            var active = SelectedApplicationWindows.FirstOrDefault(w => w.IsActive)
                         ?? SelectedApplicationWindows.FirstOrDefault();
            if (active is not null && !ReferenceEquals(SelectedWindow, active))
                SelectedWindow = active;
        }

        _ = RefreshSelectedApplicationImmediateAsync();
    }

    private async Task RefreshSelectedApplicationImmediateAsync()
    {
        var app = SelectedApplication;
        if (app is null)
            return;

        try
        {
            await RefreshApplicationIntelligenceDebouncedAsync(force: true).ConfigureAwait(false);

            if (IsWhatsAppApplicationGroup(app))
            {
                var connector = _connectorRegistry.GetConnector(WinSparkConstants.WhatsAppConnectorId);
                if (connector is not null)
                    await connector.GetStateAsync().ConfigureAwait(false);

                await _dispatcher.InvokeAsync(() =>
                {
                    var window = SelectedWindow
                                 ?? SelectedApplicationWindows
                                     .Where(w => IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                                     .OrderByDescending(w => w.IsActive)
                                     .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                                     .FirstOrDefault()
                                 ?? SelectedApplicationWindows.FirstOrDefault(w => w.IsActive)
                                 ?? SelectedApplicationWindows.FirstOrDefault();
                    if (window is not null)
                        UpdateWhatsAppSelectionState(window.ProcessName, window.Title);
                });

                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);
            }
            else if (IsBrowserApplicationGroup(app))
            {
                await _dispatcher.InvokeAsync(ApplyBrowserTitleFromSelection);
            }
            else if (IsObservedApplicationGroup(app))
            {
                await _dispatcher.InvokeAsync(ApplyAppTitleFromSelection);
            }

            if (SelectedWindow is not null &&
                !IsBrowserApplicationGroup(app) &&
                !IsObservedApplicationGroup(app))
            {
                await AnalyzeSelectedWindowAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Selection] Failed immediate refresh for {App}", app.FriendlyName);
        }
    }

    partial void OnSelectedWindowChanged(WindowItemViewModel? value)
    {
        _pinnedWindowHandle = value?.Handle;
        OnPropertyChanged(nameof(SelectedWindowDisplayTitle));
        OnPropertyChanged(nameof(ObservationPanelSubtitle));
        OnPropertyChanged(nameof(HasSelectedWindow));
        OnPropertyChanged(nameof(ShowSelectedWindowActiveIndicator));
        OnPropertyChanged(nameof(ShowGenericObservationPanel));
        if (_suppressSelectionSideEffects)
            return;

        if (value is not null)
        {
            var app = Applications.FirstOrDefault(a =>
                string.Equals(a.ProcessName, value.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (app is not null && !ReferenceEquals(SelectedApplication, app))
            {
                _suppressSelectionSideEffects = true;
                try
                {
                    SelectedApplication = app;
                }
                finally
                {
                    _suppressSelectionSideEffects = false;
                }
            }

            PinObservationToUserSelection();
            RunSelectionSideEffects();
        }
        else
        {
            UpdateBrowserSelectionState(null, null);
            CancelWindowAnalysis();
            RootControl = null;
            ControlTree.Clear();
            IntelligenceStatus = "Select a window to analyze UI controls.";
        }
    }

    private void SyncSelectedWindowsList(ApplicationGroupViewModel app)
    {
        var existingHandles = SelectedApplicationWindows.Select(w => w.Handle).ToHashSet();
        var incomingHandles = app.Windows.Select(w => w.Handle).ToHashSet();

        for (var i = SelectedApplicationWindows.Count - 1; i >= 0; i--)
        {
            if (!incomingHandles.Contains(SelectedApplicationWindows[i].Handle))
                SelectedApplicationWindows.RemoveAt(i);
        }

        foreach (var window in app.Windows)
        {
            if (!existingHandles.Contains(window.Handle))
                SelectedApplicationWindows.Add(window);
        }
    }

    private void CancelWindowAnalysis()
    {
        _analyzeCts?.Cancel();
        _analyzeCts?.Dispose();
        _analyzeCts = null;
    }

    [RelayCommand]
    private async Task AnalyzeSelectedWindowAsync()
    {
        if (SelectedWindow is null)
            return;

        var targetHandle = SelectedWindow.Handle;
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

        CancelWindowAnalysis();
        _analyzeCts = new CancellationTokenSource();
        _analyzeTargetHandle = targetHandle;
        var token = _analyzeCts.Token;

        await _dispatcher.InvokeAsync(() =>
        {
            IsAnalyzing = true;
            IntelligenceStatus = "Analyzing UI controls...";
        });

        try
        {
            var result = await _intelligenceEngine.AnalyzeWindowAsync(windowInfo, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || _analyzeTargetHandle != targetHandle)
                return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (SelectedWindow?.Handle != targetHandle)
                    return;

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

                IntelligenceStatus = SelectedWindow?.ProcessName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) == true
                    ? $"Analyzed in {result.AnalysisDuration.TotalMilliseconds:F0} ms — use Connectors tab for read/write (approval required)"
                    : $"Analyzed in {result.AnalysisDuration.TotalMilliseconds:F0} ms — control tree ready";
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer selection.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UI analysis failed");
            if (!token.IsCancellationRequested)
                await _dispatcher.InvokeAsync(() => IntelligenceStatus = $"Analysis error: {ex.Message}");
        }
        finally
        {
            if (_analyzeTargetHandle == targetHandle)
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

        if (evt.EventType == EventTypeKind.WindowActivated)
            OnWindowActivatedEvent(evt);

        if (IsWhatsAppActivityEvent(evt))
            _ = HandleWhatsAppActivityAsync();
    }

    private static bool IsWhatsAppActivityEvent(Domain.Entities.EventEntity evt)
    {
        if (evt.EventType != EventTypeKind.WindowTitleChanged &&
            evt.EventType != EventTypeKind.WindowActivated)
        {
            return false;
        }

        return IsWhatsAppObservationTarget(evt.ProcessName, evt.WindowTitle);
    }

    private async Task HandleWhatsAppActivityAsync()
    {
        if (ShouldSuppressWhatsAppActivityHandling() || IsWhatsAppForegroundScanActive)
            return;

        if (DateTime.UtcNow - _lastWhatsAppActivityHandledUtc < TimeSpan.FromSeconds(8))
            return;

        _lastWhatsAppActivityHandledUtc = DateTime.UtcNow;

        try
        {
            if (_cachedWhatsAppUnread?.Error?.Contains("not found", StringComparison.OrdinalIgnoreCase) == true)
                ClearStaleWhatsAppUnreadCache();

            await EnsureWhatsAppDiscoveryAsync().ConfigureAwait(false);
            await RefreshCommunicationMessagesAsync().ConfigureAwait(false);

            var whatsAppAgent = _communicationManager.GetAgents()
                .FirstOrDefault(a => a.AgentId == WhatsAppAgent.Id && a.IsEnabled);
            var context = whatsAppAgent is not null
                ? await whatsAppAgent.ExtractConversationContextAsync().ConfigureAwait(false)
                : await _communicationManager.ExtractContextForProcessAsync("WhatsApp").ConfigureAwait(false);
            if (context is null)
            {
                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);
                NotifyWhatsAppAutoLoopActivity();
                return;
            }

            var preview = context.Properties.TryGetValue("lastMessagePreview", out var p) ? p : string.Empty;
            TryClearAwaitingSenderReplyOnNewActivity(context.ConversationTitle, preview, context.UnreadCount);

            var shouldNotify = context.UnreadCount > _lastWhatsAppUnreadNotified ||
                               (!string.IsNullOrWhiteSpace(preview) &&
                                !preview.Equals(_lastWhatsAppMessagePreview, StringComparison.Ordinal));

            if (shouldNotify)
            {
                _lastWhatsAppUnreadNotified = Math.Max(_lastWhatsAppUnreadNotified, context.UnreadCount);
                if (!string.IsNullOrWhiteSpace(preview))
                    _lastWhatsAppMessagePreview = preview;

                var message = context.UnreadCount > 0
                    ? $"{context.UnreadCount} unread in {context.ConversationTitle}"
                    : !string.IsNullOrWhiteSpace(preview)
                        ? $"{context.ConversationTitle}: {preview}"
                        : $"Activity in {context.ConversationTitle}";

                await _dispatcher.InvokeAsync(() =>
                {
                    new ToastContentBuilder()
                        .AddText("WhatsApp")
                        .AddText(message)
                        .Show(toast => toast.ExpirationTime = DateTimeOffset.Now.AddMinutes(10));

                    ActiveCommunicationContext = context.Summary;
                    CommunicationsStatus = $"WhatsApp update at {DateTime.Now:HH:mm:ss}.";
                });
            }

            await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false).ConfigureAwait(false);

            await ReconcileAwaitingSenderRepliesAsync().ConfigureAwait(false);

            var needsForegroundNames = _cachedWhatsAppUnread is { Chats.Count: 0 } &&
                                       (_cachedWhatsAppUnread.UnreadChatCount > 0 || IsWhatsAppAutoLoopEnabled);
            if (needsForegroundNames &&
                DateTime.UtcNow - _lastWhatsAppActivityForegroundRefreshUtc > TimeSpan.FromSeconds(45))
            {
                _lastWhatsAppActivityForegroundRefreshUtc = DateTime.UtcNow;
                using var scanGuard = BeginWhatsAppForegroundScanSuppression();
                await RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: true).ConfigureAwait(false);
            }

            NotifyWhatsAppAutoLoopActivity();
            if (SelectedAppIsWhatsApp &&
                (!IsChatAwaitingSenderReply(context.ConversationTitle) ||
                 ChatHasUnreadBadgeSync(context.ConversationTitle)))
            {
                await TryAutoCaptureWhatsAppAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WhatsApp activity notification failed");
        }
    }

    public void Dispose()
    {
        _discoveryEngine.SnapshotUpdated -= OnSnapshotUpdated;
        _eventEngine.EventDetected -= OnEventDetected;
        _ruleEngine.RuleExecuted -= OnRuleExecuted;
        _notificationEngine.NotificationReceived -= OnNotificationReceived;
        _logRefreshTimer.Stop();
        CancelWindowAnalysis();
        _logRefreshLock.Dispose();
        _appIntelRefreshLock.Dispose();
        StopWhatsAppAutoLoopTimer();
        StopPassiveMonitoringTimer();
        _whatsAppFetchRelayService.RelayStatusChanged -= OnFetchRelayStatusChanged;
        _whatsAppAutoLoopLock.Dispose();
    }
}
