using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Plugins;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;
using WinSpark.PluginSDK.Base;

namespace WinSpark.Plugins.SampleCalculator;

/// <summary>
/// Sample plugin demonstrating plugin lifecycle and UWP Calculator detection.
/// </summary>
public sealed class CalculatorPlugin : ApplicationPluginBase, IEventProvider, IRuleProvider
{
    private readonly List<BusEvent> _pendingEvents = [];
    private int _pollCount;
    private bool _initialized;
    private DateTime? _initializedAtUtc;

    public override string Id => "winspark.sample.calculator";
    public override string Name => "Sample Calculator Plugin";
    public override string Version => "1.0.0";
    public override string Description => "Detects Calculator (UWP), publishes lifecycle events, and suggests automation rules.";

    public override IReadOnlyList<string> SupportedProcessNames =>
        ["applicationframehost", "calculatorapp", "CalculatorApp"];

    public IReadOnlyList<string> ProvidedEventTypes =>
        ["calculator.plugin.started", "calculator.plugin.poll", "calculator.plugin.stopped"];

    public override Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _initialized = true;
        _initializedAtUtc = DateTime.UtcNow;
        EnqueueEvent("calculator.plugin.started", "Calculator plugin initialized");
        return Task.CompletedTask;
    }

    public override Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            EnqueueEvent("calculator.plugin.stopped", $"Calculator plugin stopped after {_pollCount} polls");

        _initialized = false;
        _pendingEvents.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<BusEvent>> PollEventsAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized)
            return Task.FromResult<IReadOnlyList<BusEvent>>([]);

        _pollCount++;
        EnqueueEvent("calculator.plugin.poll", $"Poll #{_pollCount} at {_initializedAtUtc:O}");

        var batch = _pendingEvents.ToList();
        _pendingEvents.Clear();
        return Task.FromResult<IReadOnlyList<BusEvent>>(batch);
    }

    public IReadOnlyList<AutomationRuleDefinition> GetSuggestedRules() =>
    [
        new AutomationRuleDefinition
        {
            Name = "Log Calculator window opened",
            Description = "Suggested by Sample Calculator Plugin — logs when Calculator opens.",
            IsEnabled = true,
            Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened },
            Conditions =
            [
                new AutomationConditionDefinition
                {
                    TypeId = AutomationTypeIds.ConditionWindowTitleContains,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["text"] = "Calculator"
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
                        ["message"] = "Calculator window opened (suggested by Sample Calculator Plugin)"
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
