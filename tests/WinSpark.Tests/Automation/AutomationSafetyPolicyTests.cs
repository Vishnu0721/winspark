using FluentAssertions;
using Moq;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Tests.Automation;

public sealed class AutomationSafetyPolicyTests
{
    private readonly Mock<ISettingsRepository> _settings = new();

    [Theory]
    [InlineData(AutomationTypeIds.ActionLogEvent, AutomationSafetyLevel.Safe)]
    [InlineData(AutomationTypeIds.ActionShowNotification, AutomationSafetyLevel.Safe)]
    [InlineData(AutomationTypeIds.ActionInjectText, AutomationSafetyLevel.Moderate)]
    [InlineData(AutomationTypeIds.ActionCloseWindow, AutomationSafetyLevel.Dangerous)]
    public void GetActionLevel_MapsKnownActions(string actionTypeId, AutomationSafetyLevel expected)
    {
        var policy = new AutomationSafetyPolicy(_settings.Object);
        policy.GetActionLevel(actionTypeId).Should().Be(expected);
    }

    [Fact]
    public async Task EvaluateActionAsync_AllowlistsBypassConfirmation()
    {
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyAllowlistedActions, It.IsAny<CancellationToken>()))
            .ReturnsAsync($"[\"{AutomationTypeIds.ActionCloseWindow}\"]");
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyRequireDangerousConfirm, It.IsAny<CancellationToken>()))
            .ReturnsAsync("true");

        var policy = new AutomationSafetyPolicy(_settings.Object);
        var decision = await policy.EvaluateActionAsync(
            new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionCloseWindow },
            new AutomationContext(),
            CancellationToken.None);

        decision.IsAllowed.Should().BeTrue();
        decision.RequiresConfirmation.Should().BeFalse();
    }

    [Fact]
    public async Task EvaluateActionAsync_DangerousWithoutProvider_IsDenied()
    {
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyAllowlistedActions, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyRequireDangerousConfirm, It.IsAny<CancellationToken>()))
            .ReturnsAsync("true");

        var policy = new AutomationSafetyPolicy(_settings.Object);
        var decision = await policy.EvaluateActionAsync(
            new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionCloseWindow },
            new AutomationContext { Window = new WinSpark.Domain.Models.WindowInfo { ProcessName = "notepad", Title = "Untitled" } },
            CancellationToken.None);

        decision.IsAllowed.Should().BeFalse();
        decision.DenialReason.Should().Contain("confirmation provider");
    }

    [Fact]
    public async Task EvaluateActionAsync_DangerousWithConfirmation_AllowsWhenConfirmed()
    {
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyAllowlistedActions, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsSafetyRequireDangerousConfirm, It.IsAny<CancellationToken>()))
            .ReturnsAsync("true");

        var confirmation = new Mock<ISafetyConfirmationProvider>();
        confirmation.Setup(c => c.ConfirmDangerousActionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var policy = new AutomationSafetyPolicy(_settings.Object, confirmation.Object);
        var decision = await policy.EvaluateActionAsync(
            new AutomationActionDefinition { TypeId = AutomationTypeIds.ActionCloseWindow },
            new AutomationContext { Window = new WinSpark.Domain.Models.WindowInfo { ProcessName = "notepad", Title = "Untitled" } },
            CancellationToken.None);

        decision.IsAllowed.Should().BeTrue();
        decision.RequiresConfirmation.Should().BeTrue();
    }
}
