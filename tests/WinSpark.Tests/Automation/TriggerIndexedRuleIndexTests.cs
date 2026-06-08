using FluentAssertions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Automation;

public sealed class TriggerIndexedRuleIndexTests
{
    [Fact]
    public void GetRulesForTrigger_ReturnsOnlyMatchingEnabledRules()
    {
        var index = new TriggerIndexedRuleIndex();
        index.Rebuild(
        [
            CreateRule(1, AutomationTypeIds.TriggerWindowOpened, enabled: true),
            CreateRule(2, AutomationTypeIds.TriggerWindowClosed, enabled: true),
            CreateRule(3, AutomationTypeIds.TriggerWindowOpened, enabled: false),
        ]);

        var rules = index.GetRulesForTrigger(AutomationTypeIds.TriggerWindowOpened);

        rules.Should().HaveCount(1);
        rules[0].Id.Should().Be(1);
    }

    [Fact]
    public void Rebuild_WithManyRules_SupportsFastLookup()
    {
        var index = new TriggerIndexedRuleIndex();
        var rules = Enumerable.Range(1, 1200)
            .Select(i => CreateRule(i, i % 2 == 0 ? AutomationTypeIds.TriggerWindowOpened : AutomationTypeIds.TriggerWindowClosed))
            .ToList();

        index.Rebuild(rules);

        var opened = index.GetRulesForTrigger(AutomationTypeIds.TriggerWindowOpened);
        opened.Should().HaveCount(600);
    }

    [Fact]
    public void Invalidate_ClearsIndex()
    {
        var index = new TriggerIndexedRuleIndex();
        index.Rebuild([CreateRule(1, AutomationTypeIds.TriggerWindowOpened)]);
        index.Invalidate();

        index.GetAllEnabled().Should().BeEmpty();
        index.GetRulesForTrigger(AutomationTypeIds.TriggerWindowOpened).Should().BeEmpty();
    }

    private static AutomationRuleDefinition CreateRule(long id, string triggerTypeId, bool enabled = true) => new()
    {
        Id = id,
        Name = $"Rule {id}",
        IsEnabled = enabled,
        Trigger = new AutomationTriggerDefinition { TypeId = triggerTypeId },
        Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways }],
        Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionLogEvent }]
    };
}
