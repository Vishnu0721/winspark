using System.Text.Json;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation;

public sealed class AutomationSafetyPolicy : IAutomationSafetyPolicy
{
    private static readonly Dictionary<string, AutomationSafetyLevel> ActionLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        [AutomationTypeIds.ActionLogEvent] = AutomationSafetyLevel.Safe,
        [AutomationTypeIds.ActionShowNotification] = AutomationSafetyLevel.Safe,
        [AutomationTypeIds.ActionExecuteRule] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionBringToFront] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionActivateWindow] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionMinimizeWindow] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionMaximizeWindow] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionRestoreWindow] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionInjectText] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionConnectorSend] = AutomationSafetyLevel.Moderate,
        [AutomationTypeIds.ActionCloseWindow] = AutomationSafetyLevel.Dangerous,
    };

    private readonly ISettingsRepository _settings;
    private readonly ISafetyConfirmationProvider? _confirmationProvider;

    public AutomationSafetyPolicy(ISettingsRepository settings, ISafetyConfirmationProvider? confirmationProvider = null)
    {
        _settings = settings;
        _confirmationProvider = confirmationProvider;
    }

    public AutomationSafetyLevel GetActionLevel(string actionTypeId)
        => ActionLevels.TryGetValue(actionTypeId, out var level) ? level : AutomationSafetyLevel.Moderate;

    public async Task<AutomationSafetyDecision> EvaluateActionAsync(AutomationActionDefinition action, AutomationContext context, CancellationToken cancellationToken = default)
    {
        var level = GetActionLevel(action.TypeId);
        var allowlist = await GetAllowlistedActionsAsync(cancellationToken).ConfigureAwait(false);

        if (allowlist.Contains(action.TypeId, StringComparer.OrdinalIgnoreCase))
            return AutomationSafetyDecision.Allow(level);

        if (level == AutomationSafetyLevel.Safe)
            return AutomationSafetyDecision.Allow(level);

        if (level == AutomationSafetyLevel.Moderate)
            return AutomationSafetyDecision.Allow(level);

        var requireConfirm = await GetRequireDangerousConfirmationAsync(cancellationToken).ConfigureAwait(false);
        if (!requireConfirm)
            return AutomationSafetyDecision.Allow(level);

        if (_confirmationProvider is null)
            return AutomationSafetyDecision.Deny("Dangerous action blocked: no confirmation provider registered.", level);

        var target = $"{context.ProcessName} — {context.WindowTitle}";
        var confirmed = await _confirmationProvider.ConfirmDangerousActionAsync(action.TypeId, target, cancellationToken).ConfigureAwait(false);
        return confirmed
            ? AutomationSafetyDecision.Allow(level, requiresConfirmation: true)
            : AutomationSafetyDecision.Deny("User declined dangerous action.", level);
    }

    public async Task<IReadOnlyList<string>> GetAllowlistedActionsAsync(CancellationToken cancellationToken = default)
    {
        var json = await _settings.GetValueAsync(WinSparkConstants.SettingsSafetyAllowlistedActions, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
            return [];

        return Domain.Utilities.JsonStringListParser.Parse(json);
    }

    public async Task SetAllowlistedActionsAsync(IReadOnlyList<string> actionTypeIds, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(actionTypeIds);
        await _settings.SetValueAsync(WinSparkConstants.SettingsSafetyAllowlistedActions, json, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> GetRequireDangerousConfirmationAsync(CancellationToken cancellationToken = default)
    {
        var value = await _settings.GetValueAsync(WinSparkConstants.SettingsSafetyRequireDangerousConfirm, cancellationToken).ConfigureAwait(false);
        return value is null || bool.Parse(value);
    }

    public Task SetRequireDangerousConfirmationAsync(bool required, CancellationToken cancellationToken = default)
        => _settings.SetValueAsync(WinSparkConstants.SettingsSafetyRequireDangerousConfirm, required.ToString(), cancellationToken);
}
