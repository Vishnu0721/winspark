using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Toolkit.Uwp.Notifications;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Infrastructure.Automation.BuiltIn;

internal sealed class LogEventAction : IAutomationAction
{
    private readonly ILogRepository _logRepository;
    private readonly ILogger<LogEventAction> _logger;

    public LogEventAction(ILogRepository logRepository, ILogger<LogEventAction> logger)
    {
        _logRepository = logRepository;
        _logger = logger;
    }

    public string TypeId => AutomationTypeIds.ActionLogEvent;
    public string DisplayName => "Log Event";
    public string Category => "Logging";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "message", DisplayName = "Message", DataType = "string", IsRequired = false, DefaultValue = "Automation rule executed" }
        ]
    };

    public async Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        var message = definition.Parameters.TryGetValue("message", out var msg) && !string.IsNullOrWhiteSpace(msg)
            ? msg
            : $"Automation: {context.EventType} — {context.ProcessName} — {context.WindowTitle}";

        await _logRepository.InsertAsync(new Domain.Entities.LogEntity
        {
            Level = "Information",
            Message = message,
            Source = "AutomationEngine",
            TimestampUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Automation log action: {Message}", message);
        return AutomationActionResult.Succeeded(message);
    }
}

internal sealed class ShowNotificationAction : IAutomationAction
{
    private readonly ILogger<ShowNotificationAction> _logger;

    public ShowNotificationAction(ILogger<ShowNotificationAction> logger) => _logger = logger;

    public string TypeId => AutomationTypeIds.ActionShowNotification;
    public string DisplayName => "Show Notification";
    public string Category => "Notifications";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "title", DisplayName = "Title", DataType = "string", IsRequired = false, DefaultValue = "winSpark" },
            new() { Name = "message", DisplayName = "Message", DataType = "string", IsRequired = true }
        ]
    };

    public Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        var title = definition.Parameters.TryGetValue("title", out var t) ? t : "winSpark";
        var message = definition.Parameters.TryGetValue("message", out var m) ? m : context.WindowTitle;

        try
        {
            new ToastContentBuilder()
                .AddText(title)
                .AddText(message)
                .Show();

            return Task.FromResult(AutomationActionResult.Succeeded($"Notification shown: {title}"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to show toast notification");
            return Task.FromResult(AutomationActionResult.Failed(ex.Message));
        }
    }
}

internal sealed class ExecuteRuleAction : IAutomationAction
{
    private readonly IServiceProvider _serviceProvider;

    public ExecuteRuleAction(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;

    public string TypeId => AutomationTypeIds.ActionExecuteRule;
    public string DisplayName => "Execute Rule";
    public string Category => "Automation";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "ruleId", DisplayName = "Rule ID", DataType = "long", IsRequired = true }
        ]
    };

    public async Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!definition.Parameters.TryGetValue("ruleId", out var ruleIdText) || !long.TryParse(ruleIdText, out var ruleId))
            return AutomationActionResult.Failed("Invalid ruleId parameter.");

        if (context.ExecutionDepth >= WinSparkConstants.MaxRuleExecutionDepth)
            return AutomationActionResult.Failed("Maximum rule execution depth reached.");

        if (context.VisitedRuleIds.Contains(ruleId))
            return AutomationActionResult.Failed("Circular rule execution detected.");

        var ruleEngine = _serviceProvider.GetRequiredService<IRuleEngine>();
        var summary = await ruleEngine.ExecuteRuleByIdAsync(ruleId, context, cancellationToken).ConfigureAwait(false);
        if (summary is null)
            return AutomationActionResult.Failed($"Rule {ruleId} not found.");

        return summary.Success
            ? AutomationActionResult.Succeeded($"Executed rule '{summary.RuleName}'")
            : AutomationActionResult.Failed($"Rule '{summary.RuleName}' execution failed.");
    }
}

internal abstract class WindowActionBase(IWindowActionService windowActions, string typeId, string displayName, WindowActionKind actionKind) : IAutomationAction
{
    public string TypeId => typeId;
    public string DisplayName => displayName;
    public string Category => "Window Actions";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category
    };

    public async Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (context.WindowHandle == 0)
            return AutomationActionResult.Failed("No target window handle available.");

        var result = await windowActions.ExecuteAsync(new WindowActionRequest
        {
            WindowHandle = context.WindowHandle,
            Action = actionKind
        }, cancellationToken).ConfigureAwait(false);

        return result.Success
            ? AutomationActionResult.Succeeded(DisplayName)
            : AutomationActionResult.Failed(result.ErrorMessage ?? "Window action failed.");
    }
}

internal sealed class BringToFrontAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionBringToFront, "Bring Window To Front", WindowActionKind.BringToFront);
internal sealed class ActivateWindowAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionActivateWindow, "Activate Window", WindowActionKind.Activate);
internal sealed class MinimizeWindowAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionMinimizeWindow, "Minimize Window", WindowActionKind.Minimize);
internal sealed class MaximizeWindowAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionMaximizeWindow, "Maximize Window", WindowActionKind.Maximize);
internal sealed class RestoreWindowAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionRestoreWindow, "Restore Window", WindowActionKind.Restore);
internal sealed class CloseWindowAction(IWindowActionService s) : WindowActionBase(s, AutomationTypeIds.ActionCloseWindow, "Close Window", WindowActionKind.Close);

internal sealed class InjectTextAction : IAutomationAction
{
    private readonly ITextInjectionEngine _textInjection;

    public InjectTextAction(ITextInjectionEngine textInjection) => _textInjection = textInjection;

    public string TypeId => AutomationTypeIds.ActionInjectText;
    public string DisplayName => "Inject Text";
    public string Category => "Text Injection";

    public AutomationComponentDescriptor Descriptor => new()
    {
        TypeId = TypeId,
        DisplayName = DisplayName,
        Category = Category,
        Parameters =
        [
            new() { Name = "text", DisplayName = "Text", DataType = "string", IsRequired = true },
            new() { Name = "automationId", DisplayName = "Automation ID", DataType = "string", IsRequired = false },
            new() { Name = "name", DisplayName = "Control Name", DataType = "string", IsRequired = false },
            new() { Name = "sendEnter", DisplayName = "Send Enter After", DataType = "bool", IsRequired = false, DefaultValue = "false" }
        ]
    };

    public async Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
    {
        if (context.WindowHandle == 0)
            return AutomationActionResult.Failed("No target window handle.");

        if (!definition.Parameters.TryGetValue("text", out var text))
            return AutomationActionResult.Failed("Text parameter is required.");

        definition.Parameters.TryGetValue("automationId", out var automationId);
        definition.Parameters.TryGetValue("name", out var name);
        var sendEnter = definition.Parameters.TryGetValue("sendEnter", out var se) && bool.TryParse(se, out var b) && b;

        var result = await _textInjection.InjectTextAsync(new TextInjectionRequest
        {
            WindowHandle = context.WindowHandle,
            Text = text,
            Mode = TextInjectionMode.Replace,
            SendEnterAfter = sendEnter,
            Locator = new ControlLocator
            {
                WindowHandle = context.WindowHandle,
                AutomationId = automationId,
                Name = name
            }
        }, cancellationToken).ConfigureAwait(false);

        return result.Success
            ? AutomationActionResult.Succeeded($"Injected text: {text}")
            : AutomationActionResult.Failed(result.ErrorMessage ?? "Text injection failed.");
    }
}
