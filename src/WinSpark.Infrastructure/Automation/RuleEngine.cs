using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class RuleEngine : IRuleEngine, IDisposable
{
    private readonly IAutomationComponentRegistry _registry;
    private readonly IAutomationEngine _automationEngine;
    private readonly IAutomationRuleRepository _ruleRepository;
    private readonly IRuleIndex _ruleIndex;
    private readonly IEventBus _eventBus;
    private readonly ILogger<RuleEngine> _logger;

    private readonly SemaphoreSlim _evaluationLock = new(1, 1);
    private readonly object _cacheLock = new();
    private bool _indexBuilt;

    private IDisposable? _subscription;
    private EventHandler<AutomationExecutionSummary>? _automationExecutedHandler;
    private bool _isRunning;

    public event EventHandler<AutomationExecutionSummary>? RuleExecuted;

    public bool IsRunning => _isRunning;

    public RuleEngine(
        IAutomationComponentRegistry registry,
        IAutomationEngine automationEngine,
        IAutomationRuleRepository ruleRepository,
        IRuleIndex ruleIndex,
        IEventBus eventBus,
        ILogger<RuleEngine> logger)
    {
        _registry = registry;
        _automationEngine = automationEngine;
        _ruleRepository = ruleRepository;
        _ruleIndex = ruleIndex;
        _eventBus = eventBus;
        _logger = logger;

        _automationExecutedHandler = (_, summary) => RuleExecuted?.Invoke(this, summary);
        _automationEngine.RuleExecuted += _automationExecutedHandler;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_isRunning)
            return Task.CompletedTask;

        _subscription = _eventBus.Subscribe(null, OnBusEventAsync);
        _isRunning = true;
        _logger.LogInformation("Rule Engine started");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        _subscription?.Dispose();
        _subscription = null;
        _isRunning = false;
        _logger.LogInformation("Rule Engine stopped");
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<AutomationRuleDefinition>> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _ruleRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return entities.Select(AutomationRuleMapper.ToDefinition).ToList();
    }

    public async Task<long> SaveRuleAsync(AutomationRuleDefinition rule, CancellationToken cancellationToken = default)
    {
        var entity = AutomationRuleMapper.ToEntity(rule);
        long id;
        if (rule.Id > 0)
        {
            await _ruleRepository.UpdateAsync(entity, cancellationToken).ConfigureAwait(false);
            id = rule.Id;
        }
        else
        {
            id = await _ruleRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
        }

        InvalidateRuleCache();
        return id;
    }

    public async Task DeleteRuleAsync(long ruleId, CancellationToken cancellationToken = default)
    {
        await _ruleRepository.DeleteAsync(ruleId, cancellationToken).ConfigureAwait(false);
        InvalidateRuleCache();
    }

    public async Task SetRuleEnabledAsync(long ruleId, bool enabled, CancellationToken cancellationToken = default)
    {
        await _ruleRepository.SetEnabledAsync(ruleId, enabled, cancellationToken).ConfigureAwait(false);
        InvalidateRuleCache();
    }

    public async Task EvaluateEventAsync(BusEvent busEvent, CancellationToken cancellationToken = default)
    {
        await _evaluationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            var triggerTypeId = BusEventTriggerMapper.MapToTriggerTypeId(busEvent);
            var rules = triggerTypeId is not null
                ? _ruleIndex.GetRulesForTrigger(triggerTypeId)
                : _ruleIndex.GetAllEnabled();
            var context = BuildContext(busEvent);

            foreach (var rule in rules)
            {
                if (!await MatchesRuleAsync(rule, busEvent, context, cancellationToken).ConfigureAwait(false))
                    continue;

                var visited = new HashSet<long>(context.VisitedRuleIds);
                if (rule.Id > 0)
                    visited.Add(rule.Id);

                var executionContext = context with
                {
                    Rule = rule,
                    Source = $"RuleEngine:{rule.Name}",
                    ExecutionDepth = context.ExecutionDepth + 1,
                    VisitedRuleIds = visited
                };

                await _automationEngine.ExecuteRuleAsync(rule, executionContext, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _evaluationLock.Release();
        }
    }

    public async Task<AutomationExecutionSummary?> ExecuteRuleByIdAsync(long ruleId, AutomationContext context, CancellationToken cancellationToken = default)
    {
        if (context.ExecutionDepth >= WinSparkConstants.MaxRuleExecutionDepth)
        {
            _logger.LogWarning("Rule execution depth limit reached ({Depth})", context.ExecutionDepth);
            return new AutomationExecutionSummary
            {
                RuleId = ruleId,
                RuleName = "Depth Limit",
                Success = false,
                ExecutedAtUtc = DateTime.UtcNow
            };
        }

        if (context.VisitedRuleIds.Contains(ruleId))
        {
            _logger.LogWarning("Circular rule execution detected for rule {RuleId}", ruleId);
            return new AutomationExecutionSummary
            {
                RuleId = ruleId,
                RuleName = "Cycle Detected",
                Success = false,
                ExecutedAtUtc = DateTime.UtcNow
            };
        }

        var entity = await _ruleRepository.GetByIdAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        var rule = AutomationRuleMapper.ToDefinition(entity);
        var executionContext = context with
        {
            Rule = rule,
            Source = $"Manual:{rule.Name}",
            ExecutionDepth = context.ExecutionDepth + 1,
            VisitedRuleIds = new HashSet<long>(context.VisitedRuleIds) { ruleId }
        };

        return await _automationEngine.ExecuteRuleAsync(rule, executionContext, cancellationToken).ConfigureAwait(false);
    }

    private async Task OnBusEventAsync(BusEvent busEvent, CancellationToken cancellationToken)
    {
        if (!_isRunning)
            return;

        try
        {
            await EvaluateEventAsync(busEvent, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rule evaluation failed for event {EventType}", busEvent.EventType);
        }
    }

    private async Task EnsureIndexAsync(CancellationToken cancellationToken)
    {
        lock (_cacheLock)
        {
            if (_indexBuilt) return;
        }

        var entities = await _ruleRepository.GetEnabledAsync(cancellationToken).ConfigureAwait(false);
        var rules = entities.Select(AutomationRuleMapper.ToDefinition).ToList();
        _ruleIndex.Rebuild(rules);

        lock (_cacheLock)
        {
            _indexBuilt = true;
        }
    }

    private void InvalidateRuleCache()
    {
        lock (_cacheLock)
        {
            _indexBuilt = false;
        }
        _ruleIndex.Invalidate();
    }

    private async Task<bool> MatchesRuleAsync(AutomationRuleDefinition rule, BusEvent busEvent, AutomationContext context, CancellationToken cancellationToken)
    {
        var trigger = _registry.GetTrigger(rule.Trigger.TypeId);
        if (trigger is null || !trigger.Matches(busEvent, rule.Trigger))
            return false;

        if (!AutomationRuleMatcher.MatchesTriggerParameters(rule.Trigger, context))
            return false;

        if (!AutomationRuleMatcher.PassesUnreadGate(rule, context))
            return false;

        if (rule.Conditions.Count == 0)
            return true;

        foreach (var conditionDef in rule.Conditions)
        {
            var condition = _registry.GetCondition(conditionDef.TypeId);
            if (condition is null)
                return false;

            if (!await condition.EvaluateAsync(context, conditionDef, cancellationToken).ConfigureAwait(false))
                return false;
        }

        return true;
    }

    private static AutomationContext BuildContext(BusEvent busEvent)
    {
        var context = new AutomationContext
        {
            Source = busEvent.Source,
            Category = busEvent.Category,
            EventType = busEvent.EventType,
            OccurredAtUtc = busEvent.OccurredAtUtc
        };

        return busEvent.Payload switch
        {
            Domain.Entities.EventEntity evt => context with { WindowEvent = evt },
            Domain.Entities.NotificationEntity notification => context with { Notification = notification },
            WindowInfo window => context with { Window = window },
            AutomationContext existing => existing,
            _ => context
        };
    }

    public void Dispose()
    {
        _subscription?.Dispose();
        if (_automationExecutedHandler is not null)
        {
            _automationEngine.RuleExecuted -= _automationExecutedHandler;
            _automationExecutedHandler = null;
        }

        _evaluationLock.Dispose();
    }
}
