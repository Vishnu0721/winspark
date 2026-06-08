using FluentAssertions;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Performance;

public sealed class PlatformPerformanceTests
{
    [Fact]
    public void RuleIndex_1000Rules_LookupUnder50ms()
    {
        var index = new TriggerIndexedRuleIndex();
        var rules = Enumerable.Range(1, 1000).Select(i => new AutomationRuleDefinition
        {
            Id = i,
            Name = $"Rule {i}",
            IsEnabled = true,
            Trigger = new AutomationTriggerDefinition
            {
                TypeId = i % 2 == 0
                    ? AutomationTypeIds.TriggerWindowOpened
                    : AutomationTypeIds.TriggerProcessStarted
            }
        }).ToList();

        index.Rebuild(rules);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++)
            _ = index.GetRulesForTrigger(AutomationTypeIds.TriggerWindowOpened);
        sw.Stop();

        sw.ElapsedMilliseconds.Should().BeLessThan(50);
    }

    [Fact]
    public void WindowSnapshot_Simulate100Windows_CompletesQuickly()
    {
        var windows = Enumerable.Range(1, 100).Select(i => new WinSpark.Domain.Models.WindowInfo
        {
            Handle = i,
            Title = $"Window {i}",
            ProcessName = $"app{i % 10}.exe",
            FriendlyName = $"App {i % 10}",
            ProcessId = 1000 + i
        }).ToList();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var grouped = windows
            .GroupBy(w => w.FriendlyName)
            .OrderBy(g => g.Key)
            .ToList();
        sw.Stop();

        grouped.Should().HaveCountGreaterThan(0);
        sw.ElapsedMilliseconds.Should().BeLessThan(100);
    }
}
