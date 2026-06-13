using Microsoft.Extensions.DependencyInjection;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Infrastructure.Automation.BuiltIn;

namespace WinSpark.Infrastructure.Automation;

internal static class AutomationBootstrapper
{
    public static void RegisterBuiltInComponents(IAutomationComponentRegistry registry, IServiceProvider serviceProvider)
    {
        registry.RegisterTrigger(new WindowOpenedTrigger());
        registry.RegisterTrigger(new WindowClosedTrigger());
        registry.RegisterTrigger(new WindowActivatedTrigger());
        registry.RegisterTrigger(new WindowTitleChangedTrigger());
        registry.RegisterTrigger(new ProcessStartedTrigger());
        registry.RegisterTrigger(new ProcessExitedTrigger());
        registry.RegisterTrigger(new NotificationReceivedTrigger());

        registry.RegisterCondition(new AlwaysTrueCondition());
        registry.RegisterCondition(new ProcessNameEqualsCondition());
        registry.RegisterCondition(new ProcessNameContainsCondition());
        registry.RegisterCondition(new WindowTitleContainsCondition());
        registry.RegisterCondition(new WindowTitleEqualsCondition());

        registry.RegisterAction(serviceProvider.GetRequiredService<LogEventAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<ShowNotificationAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<ExecuteRuleAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<BringToFrontAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<ActivateWindowAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<MinimizeWindowAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<MaximizeWindowAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<RestoreWindowAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<CloseWindowAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<InjectTextAction>());
        registry.RegisterAction(serviceProvider.GetRequiredService<ConnectorSendAction>());
    }
}
