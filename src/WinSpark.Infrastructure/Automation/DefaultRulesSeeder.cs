using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class DefaultRulesSeeder
{
    private readonly IAutomationRuleRepository _ruleRepository;
    private readonly ILogger<DefaultRulesSeeder> _logger;

    public DefaultRulesSeeder(IAutomationRuleRepository ruleRepository, ILogger<DefaultRulesSeeder> logger)
    {
        _ruleRepository = ruleRepository;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = await _ruleRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        if (existing.Count > 0)
            return;

        var rules = new[]
        {
            new AutomationRuleDefinition
            {
                Name = "Log Window Opened",
                Description = "Logs an event when any window is opened.",
                IsEnabled = false,
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerWindowOpened },
                Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways }],
                Actions = [new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionLogEvent,
                    Parameters = new Dictionary<string, string> { ["message"] = "Window opened: automation rule triggered" }
                }]
            },
            new AutomationRuleDefinition
            {
                Name = "Notify Process Started",
                Description = "Shows a notification when a new process starts.",
                IsEnabled = false,
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerProcessStarted },
                Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways }],
                Actions = [new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionShowNotification,
                    Parameters = new Dictionary<string, string>
                    {
                        ["title"] = "Process Started",
                        ["message"] = "A new process was detected by winSpark."
                    }
                }]
            },
            new AutomationRuleDefinition
            {
                Name = "Log Notification Received",
                Description = "Logs when a Windows notification is captured.",
                IsEnabled = true,
                Trigger = new AutomationTriggerDefinition { TypeId = AutomationTypeIds.TriggerNotificationReceived },
                Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways }],
                Actions = [new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionLogEvent,
                    Parameters = new Dictionary<string, string> { ["message"] = "Notification received" }
                }]
            }
        };

        foreach (var rule in rules)
        {
            var entity = AutomationRuleMapper.ToEntity(rule);
            await _ruleRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Seeded {Count} default automation rules", rules.Length);
    }
}
