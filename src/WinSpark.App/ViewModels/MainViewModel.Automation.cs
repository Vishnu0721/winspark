using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.App.Services;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IRuleEngine _ruleEngine = null!;
    private IAutomationComponentRegistry _componentRegistry = null!;
    private INotificationMonitoringEngine _notificationEngine = null!;
    private IApplicationProfilingService _profilingService = null!;
    private IWindowActionService _windowActionService = null!;
    private ITextInjectionEngine _textInjectionEngine = null!;
    private IAuditTrailRepository _auditTrailRepository = null!;
    private AutomationComponentCatalog _ruleCatalog = null!;
    private PluginRuleCatalogService _pluginRuleCatalog = null!;

    // Automation Dashboard
    [ObservableProperty] private int _enabledRuleCount;
    [ObservableProperty] private int _totalRuleCount;
    [ObservableProperty] private int _notificationCount;
    [ObservableProperty] private int _auditSuccessCount;
    [ObservableProperty] private int _auditFailureCount;

    // Rule Manager
    [ObservableProperty] private RuleItemViewModel? _selectedRule;
    [ObservableProperty] private string _newRuleName = string.Empty;
    [ObservableProperty] private string _newRuleDescription = string.Empty;
    [ObservableProperty] private CatalogItem? _selectedTrigger;
    [ObservableProperty] private CatalogItem? _selectedCondition;
    [ObservableProperty] private CatalogItem? _selectedAction;
    [ObservableProperty] private string _ruleBuilderSearch = string.Empty;
    [ObservableProperty] private string _ruleParameterProcessName = string.Empty;
    [ObservableProperty] private string _ruleParameterMessage = "Automation rule executed";
    [ObservableProperty] private bool _newRuleEnabled = true;
    [ObservableProperty] private SuggestedRuleItem? _selectedSuggestedRule;
    [ObservableProperty] private string _suggestedRuleStatus = "Import rules contributed by plugins.";

    // Application Profile
    [ObservableProperty] private string _profileStatus = "Select an application and click Build Profile.";
    [ObservableProperty] private bool _isProfiling;
    [ObservableProperty] private ApplicationProfile? _currentProfile;
    public ObservableCollection<ControlPatternSummary> ProfileControls { get; } = [];
    public ObservableCollection<string> ProfilePatterns { get; } = [];
    public ObservableCollection<string> ProfileCapabilities { get; } = [];

    // Action Console
    [ObservableProperty] private string _actionConsoleInput = string.Empty;
    [ObservableProperty] private string _actionConsoleStatus = "Ready";

    public ObservableCollection<RuleItemViewModel> Rules { get; } = [];
    public ObservableCollection<NotificationItemViewModel> Notifications { get; } = [];
    public ObservableCollection<AuditItemViewModel> AuditTrail { get; } = [];
    public ObservableCollection<ActionConsoleEntryViewModel> ActionConsole { get; } = [];

    public ObservableCollection<CatalogItem> AvailableTriggers { get; } = [];
    public ObservableCollection<CatalogItem> AvailableConditions { get; } = [];
    public ObservableCollection<CatalogItem> AvailableActions { get; } = [];
    public ObservableCollection<SuggestedRuleItem> SuggestedRules { get; } = [];

    private Dictionary<string, string> _triggerNameMap = new();
    private Dictionary<string, string> _conditionNameMap = new();
    private Dictionary<string, string> _actionNameMap = new();

    private void InitializeAutomation(
        IRuleEngine ruleEngine,
        IAutomationComponentRegistry componentRegistry,
        INotificationMonitoringEngine notificationEngine,
        IApplicationProfilingService profilingService,
        IWindowActionService windowActionService,
        ITextInjectionEngine textInjectionEngine,
        IAuditTrailRepository auditTrailRepository,
        AutomationComponentCatalog ruleCatalog,
        PluginRuleCatalogService pluginRuleCatalog)
    {
        _ruleEngine = ruleEngine;
        _componentRegistry = componentRegistry;
        _notificationEngine = notificationEngine;
        _profilingService = profilingService;
        _windowActionService = windowActionService;
        _textInjectionEngine = textInjectionEngine;
        _auditTrailRepository = auditTrailRepository;
        _ruleCatalog = ruleCatalog;
        _pluginRuleCatalog = pluginRuleCatalog;

        RefreshComponentNameMaps();
        RefreshRuleBuilderCatalog();
        RefreshSuggestedRules();

        _ruleEngine.RuleExecuted += OnRuleExecuted;
        _notificationEngine.NotificationReceived += OnNotificationReceived;
    }

    partial void OnRuleBuilderSearchChanged(string value)
    {
        RefreshRuleBuilderCatalog();
        RefreshSuggestedRules();
    }

    private void RefreshComponentNameMaps()
    {
        _triggerNameMap = _componentRegistry.GetTriggerDescriptors().ToDictionary(d => d.TypeId, d => d.DisplayName);
        _conditionNameMap = _componentRegistry.GetConditionDescriptors().ToDictionary(d => d.TypeId, d => d.DisplayName);
        _actionNameMap = _componentRegistry.GetActionDescriptors().ToDictionary(d => d.TypeId, d => d.DisplayName);
    }

    public void RefreshPluginContributions()
    {
        RefreshComponentNameMaps();
        RefreshRuleBuilderCatalog();
        RefreshSuggestedRules();
    }

    private void RefreshSuggestedRules()
    {
        SuggestedRules.Clear();
        foreach (var item in _pluginRuleCatalog.GetSuggestedRules(RuleBuilderSearch))
            SuggestedRules.Add(item);

        SuggestedRuleStatus = SuggestedRules.Count > 0
            ? $"{SuggestedRules.Count} suggested rule(s) from plugins"
            : "No plugin-suggested rules found. Install plugins to contribute rules.";
    }

    private void RefreshRuleBuilderCatalog()
    {
        var triggerTypeId = SelectedTrigger?.TypeId;
        var conditionTypeId = SelectedCondition?.TypeId;
        var actionTypeId = SelectedAction?.TypeId;

        AvailableTriggers.Clear();
        foreach (var item in _ruleCatalog.GetTriggers(RuleBuilderSearch))
            AvailableTriggers.Add(item);

        AvailableConditions.Clear();
        foreach (var item in _ruleCatalog.GetConditions(RuleBuilderSearch))
            AvailableConditions.Add(item);

        AvailableActions.Clear();
        foreach (var item in _ruleCatalog.GetActions(RuleBuilderSearch))
            AvailableActions.Add(item);

        SelectedTrigger = AvailableTriggers.FirstOrDefault(i => i.TypeId == triggerTypeId)
                          ?? AvailableTriggers.FirstOrDefault();
        SelectedCondition = AvailableConditions.FirstOrDefault(i => i.TypeId == conditionTypeId)
                            ?? AvailableConditions.FirstOrDefault();
        SelectedAction = AvailableActions.FirstOrDefault(i => i.TypeId == actionTypeId)
                         ?? AvailableActions.FirstOrDefault();
    }

    private async Task InitializeAutomationAsync()
    {
        await RefreshRulesAsync().ConfigureAwait(false);
        await RefreshNotificationsAsync().ConfigureAwait(false);
        await RefreshAuditTrailAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(UpdateAutomationDashboard);
    }

    private void OnRuleExecuted(object? sender, AutomationExecutionSummary summary)
    {
        _dispatcher.InvokeAsync(() =>
        {
            ActionConsole.Insert(0, new ActionConsoleEntryViewModel
            {
                Timestamp = summary.ExecutedAtUtc,
                Action = $"Rule: {summary.RuleName}",
                Target = "Automation",
                Success = summary.Success,
                Message = summary.Success ? "Rule executed successfully" : "Rule execution had failures"
            });
            UpdateAutomationDashboard();
        });
        _ = RefreshAuditTrailAsync();
    }

    private void OnNotificationReceived(object? sender, Domain.Entities.NotificationEntity notification)
    {
        _dispatcher.InvokeAsync(() =>
        {
            Notifications.Insert(0, new NotificationItemViewModel(notification));
            while (Notifications.Count > 500) Notifications.RemoveAt(Notifications.Count - 1);
            NotificationCount = Notifications.Count;
        });

        if (IsWhatsAppNotification(notification))
        {
            _whatsAppSidebarScanner.InvalidateCache();
            ClearStaleWhatsAppUnreadCache();
            var clearedAwaiting = TryClearAwaitingFromNotification(notification);
            _ = RefreshWhatsAppUnreadUiAsync(requireForegroundCapture: false);
            if (clearedAwaiting && IsWhatsAppAutoLoopEnabled)
                _ = TriggerWhatsAppAutoLoopAsync(force: true);
            else
                NotifyWhatsAppAutoLoopActivity();
        }
    }

    [RelayCommand]
    private async Task RefreshRulesAsync()
    {
        var rules = await _ruleEngine.GetRulesAsync().ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            Rules.Clear();
            foreach (var rule in rules)
            {
                var vm = new RuleItemViewModel();
                vm.UpdateFrom(rule, _triggerNameMap, _conditionNameMap, _actionNameMap);
                Rules.Add(vm);
            }
            UpdateAutomationDashboard();
        });
    }

    [RelayCommand]
    private void ImportSuggestedRule(SuggestedRuleItem? item)
    {
        if (item is null) return;

        var rule = item.Rule;
        NewRuleName = rule.Name;
        NewRuleDescription = string.IsNullOrWhiteSpace(rule.Description)
            ? $"Imported from {item.PluginName}"
            : rule.Description;
        NewRuleEnabled = rule.IsEnabled;

        SelectedTrigger = AvailableTriggers.FirstOrDefault(t => t.TypeId == rule.Trigger.TypeId)
            ?? AvailableTriggers.FirstOrDefault();

        var firstCondition = rule.Conditions.FirstOrDefault();
        if (firstCondition is not null)
        {
            SelectedCondition = AvailableConditions.FirstOrDefault(c => c.TypeId == firstCondition.TypeId)
                ?? AvailableConditions.FirstOrDefault();

            if (firstCondition.Parameters.TryGetValue("processName", out var processName))
                RuleParameterProcessName = processName;
            else if (firstCondition.Parameters.TryGetValue("text", out var text))
                RuleParameterProcessName = text;
        }

        var firstAction = rule.Actions.FirstOrDefault();
        if (firstAction is not null)
        {
            SelectedAction = AvailableActions.FirstOrDefault(a => a.TypeId == firstAction.TypeId)
                ?? AvailableActions.FirstOrDefault();

            if (firstAction.Parameters.TryGetValue("message", out var message))
                RuleParameterMessage = message;
        }

        SuggestedRuleStatus = $"Imported '{rule.Name}' from {item.PluginName}. Review and click Create Rule.";
    }

    [RelayCommand]
    private async Task CreateRuleAsync()
    {
        if (string.IsNullOrWhiteSpace(NewRuleName))
            return;

        var conditions = new List<AutomationConditionDefinition>();
        var conditionTypeId = SelectedCondition?.TypeId ?? AutomationTypeIds.ConditionAlways;
        if (!string.Equals(conditionTypeId, AutomationTypeIds.ConditionAlways, StringComparison.OrdinalIgnoreCase))
        {
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(RuleParameterProcessName))
            {
                if (conditionTypeId is AutomationTypeIds.ConditionProcessNameEquals or AutomationTypeIds.ConditionProcessNameContains)
                    parameters[conditionTypeId == AutomationTypeIds.ConditionProcessNameEquals ? "processName" : "text"] = RuleParameterProcessName;
                else
                    parameters["text"] = RuleParameterProcessName;
            }

            conditions.Add(new AutomationConditionDefinition
            {
                TypeId = conditionTypeId,
                Parameters = parameters
            });
        }
        else
        {
            conditions.Add(new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways });
        }

        var actionParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["message"] = RuleParameterMessage
        };

        var rule = new AutomationRuleDefinition
        {
            Name = NewRuleName.Trim(),
            Description = NewRuleDescription.Trim(),
            IsEnabled = NewRuleEnabled,
            Trigger = new AutomationTriggerDefinition { TypeId = SelectedTrigger?.TypeId ?? AutomationTypeIds.TriggerWindowOpened },
            Conditions = conditions,
            Actions =
            [
                new AutomationActionDefinition
                {
                    TypeId = SelectedAction?.TypeId ?? AutomationTypeIds.ActionLogEvent,
                    Parameters = actionParams
                }
            ]
        };

        await _ruleEngine.SaveRuleAsync(rule).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            NewRuleName = string.Empty;
            NewRuleDescription = string.Empty;
        });
        await RefreshRulesAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ToggleRuleEnabledAsync(RuleItemViewModel? rule)
    {
        if (rule is null) return;
        var newState = !rule.IsEnabled;
        await _ruleEngine.SetRuleEnabledAsync(rule.Id, newState).ConfigureAwait(false);
        await RefreshRulesAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task DeleteRuleAsync(RuleItemViewModel? rule)
    {
        if (rule is null) return;
        await _ruleEngine.DeleteRuleAsync(rule.Id).ConfigureAwait(false);
        await RefreshRulesAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task RefreshNotificationsAsync()
    {
        var items = await _notificationEngine.GetRecentNotificationsAsync(100).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            Notifications.Clear();
            foreach (var n in items)
                Notifications.Add(new NotificationItemViewModel(n));
            NotificationCount = Notifications.Count;
        });
    }

    [RelayCommand]
    private async Task RefreshAuditTrailAsync()
    {
        var items = await _auditTrailRepository.GetRecentAsync(200).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            AuditTrail.Clear();
            foreach (var a in items)
                AuditTrail.Add(new AuditItemViewModel(a));
            UpdateAutomationDashboard();
        });
    }

    [RelayCommand]
    private async Task BuildProfileAsync()
    {
        if (SelectedApplication is null || IsProfiling) return;

        await _dispatcher.InvokeAsync(() =>
        {
            IsProfiling = true;
            ProfileStatus = "Building application profile...";
        });

        try
        {
            var windows = SelectedApplication.Windows.Select(w => new WindowInfo
            {
                Handle = w.Handle,
                Title = w.Title,
                ProcessName = w.ProcessName,
                FriendlyName = w.FriendlyName,
                ProcessId = w.ProcessId,
                ExecutablePath = w.ExecutablePath,
                MemoryBytes = w.MemoryBytes,
                CpuPercent = w.CpuPercent,
                StartTimeUtc = w.StartTimeUtc,
                WindowState = w.WindowState,
                IsActive = w.IsActive
            }).ToList();

            var profile = await _profilingService.BuildProfileAsync(SelectedApplication.ProcessName, windows).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() => ApplyProfile(profile));
        }
        catch (Exception ex)
        {
            await _dispatcher.InvokeAsync(() => ProfileStatus = $"Profile error: {ex.Message}");
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsProfiling = false);
        }
    }

    private async Task LoadProfileForSelectedAppAsync()
    {
        if (SelectedApplication is null)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                CurrentProfile = null;
                ProfileControls.Clear();
                ProfilePatterns.Clear();
                ProfileCapabilities.Clear();
                ProfileStatus = "Select an application and click Build Profile.";
            });
            return;
        }

        var profile = await _profilingService.GetProfileAsync(SelectedApplication.ProcessName).ConfigureAwait(false);
        if (profile is null)
        {
            await _dispatcher.InvokeAsync(() => ProfileStatus = "No profile yet. Click Build Profile.");
            return;
        }

        await _dispatcher.InvokeAsync(() => ApplyProfile(profile));
    }

    private void ApplyProfile(ApplicationProfile profile)
    {
        CurrentProfile = profile;
        ProfileControls.Clear();
        foreach (var c in profile.DetectedControls)
            ProfileControls.Add(c);
        ProfilePatterns.Clear();
        foreach (var p in profile.DetectedPatterns)
            ProfilePatterns.Add(p);
        ProfileCapabilities.Clear();
        foreach (var c in profile.AutomationCapabilities)
            ProfileCapabilities.Add(c);
        ProfileStatus = $"Profile built at {profile.ProfiledAtUtc.ToLocalTime():g}";
    }

    [RelayCommand]
    private async Task ExecuteBringToFrontAsync()
    {
        if (SelectedWindow is null) return;
        await ExecuteWindowActionAsync(WindowActionKind.BringToFront, "Bring To Front").ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ExecuteActivateAsync()
    {
        if (SelectedWindow is null) return;
        await ExecuteWindowActionAsync(WindowActionKind.Activate, "Activate").ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ExecuteInjectTextAsync()
    {
        if (SelectedWindow is null || string.IsNullOrWhiteSpace(ActionConsoleInput)) return;

        await _dispatcher.InvokeAsync(() => ActionConsoleStatus = "Injecting text...");
        var result = await _textInjectionEngine.ReplaceTextAsync(
            SelectedWindow.Handle,
            new ControlLocator { WindowHandle = SelectedWindow.Handle },
            ActionConsoleInput).ConfigureAwait(false);

        LogAction("Inject Text", SelectedWindow.Title, result.Success, result.ErrorMessage ?? result.AppliedText ?? "OK");
        await _dispatcher.InvokeAsync(() =>
            ActionConsoleStatus = result.Success ? "Text injected" : result.ErrorMessage ?? "Failed");
    }

    private async Task ExecuteWindowActionAsync(WindowActionKind kind, string name)
    {
        if (SelectedWindow is null) return;
        await _dispatcher.InvokeAsync(() => ActionConsoleStatus = $"Executing {name}...");
        var result = await _windowActionService.ExecuteAsync(new WindowActionRequest
        {
            WindowHandle = SelectedWindow.Handle,
            Action = kind
        }).ConfigureAwait(false);

        LogAction(name, SelectedWindow.Title, result.Success, result.ErrorMessage ?? "OK");
        await _dispatcher.InvokeAsync(() =>
            ActionConsoleStatus = result.Success ? $"{name} completed" : result.ErrorMessage ?? "Failed");
    }

    private void LogAction(string action, string target, bool success, string message)
    {
        _dispatcher.InvokeAsync(() =>
        {
            ActionConsole.Insert(0, new ActionConsoleEntryViewModel
            {
                Timestamp = DateTime.UtcNow,
                Action = action,
                Target = target,
                Success = success,
                Message = message
            });
        });
    }

    private void UpdateAutomationDashboard()
    {
        TotalRuleCount = Rules.Count;
        EnabledRuleCount = Rules.Count(r => r.IsEnabled);
        NotificationCount = Notifications.Count;
        AuditSuccessCount = AuditTrail.Count(a => a.Success);
        AuditFailureCount = AuditTrail.Count(a => !a.Success);
    }
}
