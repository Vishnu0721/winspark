using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Automation;

public sealed class AutomationEngineTests
{
    [Fact]
    public async Task ExecuteActionAsync_BlockedBySafetyPolicy_DoesNotRunAction()
    {
        var registry = new AutomationComponentRegistry();
        registry.RegisterAction(new StubAutomationAction(AutomationTypeIds.ActionCloseWindow));

        var safety = new Mock<IAutomationSafetyPolicy>();
        safety.Setup(s => s.EvaluateActionAsync(It.IsAny<AutomationActionDefinition>(), It.IsAny<AutomationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AutomationSafetyDecision.Deny("blocked", Domain.Enums.AutomationSafetyLevel.Dangerous));

        var engine = new AutomationEngine(registry, safety.Object, Mock.Of<IAuditTrailRepository>(), NullLogger<AutomationEngine>.Instance);

        var result = await engine.ExecuteActionAsync(
            new AutomationContext(),
            new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionCloseWindow });

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("blocked");
    }

    private sealed class StubAutomationAction(string typeId) : IAutomationAction
    {
        public string TypeId => typeId;
        public string DisplayName => typeId;
        public string Category => "Test";
        public WinSpark.Domain.Models.AutomationComponentDescriptor Descriptor => new() { TypeId = typeId, DisplayName = typeId, Category = "Test" };
        public Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
            => Task.FromResult(AutomationActionResult.Succeeded("executed"));
    }
}
