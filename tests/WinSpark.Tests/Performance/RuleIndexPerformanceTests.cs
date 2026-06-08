using System.Diagnostics;
using FluentAssertions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Performance;

public sealed class RuleIndexPerformanceTests
{
    [Fact]
    public void Lookup_1000Rules_CompletesUnder50Milliseconds()
    {
        var index = new TriggerIndexedRuleIndex();
        var rules = Enumerable.Range(1, 1000)
            .Select(i => new AutomationRuleDefinition
            {
                Id = i,
                Name = $"Rule {i}",
                IsEnabled = true,
                Trigger = new AutomationTriggerDefinition
                {
                    TypeId = i % 7 == 0 ? AutomationTypeIds.TriggerWindowOpened : AutomationTypeIds.TriggerWindowClosed
                },
                Conditions = [new AutomationConditionDefinition { TypeId = AutomationTypeIds.ConditionAlways }],
                Actions = [new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionLogEvent }]
            })
            .ToList();

        index.Rebuild(rules);

        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++)
            _ = index.GetRulesForTrigger(AutomationTypeIds.TriggerWindowOpened);
        sw.Stop();

        sw.ElapsedMilliseconds.Should().BeLessThan(50);
    }
}
