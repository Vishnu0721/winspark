using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;
using WinSpark.PluginSDK.Base;

namespace WinSpark.Plugins.SampleNotepad;

/// <summary>
/// Sample plugin demonstrating event publishing, rule suggestions, and window analysis for Notepad.
/// </summary>
public sealed class NotepadPlugin : ApplicationPluginBase, IEventProvider, IRuleProvider, IWindowAnalyzer
{
    private readonly List<BusEvent> _pendingEvents = [];
    private bool _initialized;

    public override string Id => "winspark.sample.notepad";
    public override string Name => "Sample Notepad Plugin";
    public override string Version => "1.0.0";
    public override string Description => "Detects Notepad, publishes plugin events, suggests rules, and provides window analysis.";

    public override IReadOnlyList<string> SupportedProcessNames => ["notepad", "Notepad"];

    public IReadOnlyList<string> ProvidedEventTypes =>
        ["notepad.plugin.initialized", "notepad.plugin.heartbeat"];

    public override Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _initialized = true;
        EnqueueEvent("notepad.plugin.initialized", "Notepad plugin initialized");
        return Task.CompletedTask;
    }

    public override Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        _pendingEvents.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<BusEvent>> PollEventsAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            EnqueueEvent("notepad.plugin.heartbeat", "Notepad plugin heartbeat");

        var batch = _pendingEvents.ToList();
        _pendingEvents.Clear();
        return Task.FromResult<IReadOnlyList<BusEvent>>(batch);
    }

    public IReadOnlyList<AutomationRuleDefinition> GetSuggestedRules() =>
    [
        new AutomationRuleDefinition
        {
            Name = "Log when Notepad opens",
            Description = "Suggested by Sample Notepad Plugin — logs an event when Notepad starts.",
            IsEnabled = true,
            Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened },
            Conditions =
            [
                new AutomationConditionDefinition
                {
                    TypeId = AutomationTypeIds.ConditionProcessNameContains,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["text"] = "notepad"
                    }
                }
            ],
            Actions =
            [
                new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionLogEvent,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["message"] = "Notepad window opened (suggested by Sample Notepad Plugin)"
                    }
                }
            ]
        },
        new AutomationRuleDefinition
        {
            Name = "Notify on Notepad activation",
            Description = "Shows a notification when Notepad becomes the active window.",
            IsEnabled = false,
            Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowActivated },
            Conditions =
            [
                new AutomationConditionDefinition
                {
                    TypeId = AutomationTypeIds.ConditionProcessNameEquals,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["processName"] = "Notepad.exe"
                    }
                }
            ],
            Actions =
            [
                new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionShowNotification,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["title"] = "Notepad Active",
                        ["message"] = "Notepad is now the foreground window."
                    }
                }
            ]
        }
    ];

    public Task<IReadOnlyList<AutomationRuleDefinition>> GetRulesForProcessAsync(
        string processName,
        CancellationToken cancellationToken = default)
    {
        if (!SupportsProcess(processName))
            return Task.FromResult<IReadOnlyList<AutomationRuleDefinition>>([]);

        return Task.FromResult(GetSuggestedRules());
    }

    public bool CanAnalyze(WindowInfo window) =>
        SupportsProcess(window.ProcessName);

    public Task<WindowIntelligenceResult> AnalyzeAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var result = new WindowIntelligenceResult
        {
            WindowHandle = window.Handle,
            WindowTitle = window.Title,
            ProcessName = window.ProcessName,
            ProcessId = window.ProcessId,
            AnalyzedAtUtc = DateTime.UtcNow,
            RootControl = new UiControlInfo
            {
                Name = "NotepadDocument",
                ControlType = ControlTypeKind.Document,
                HelpText = "Document area detected by Sample Notepad Plugin",
                Children =
                [
                    new UiControlInfo
                    {
                        Name = "TextEditor",
                        ControlType = ControlTypeKind.TextBox,
                        Value = window.Title,
                        HelpText = "Plain text editor"
                    }
                ]
            }
        };

        return Task.FromResult(result);
    }

    private void EnqueueEvent(string eventType, string details)
    {
        _pendingEvents.Add(new BusEvent
        {
            Category = BusEventCategory.System,
            EventType = eventType,
            Source = Id,
            Payload = details,
            OccurredAtUtc = DateTime.UtcNow
        });
    }
}
