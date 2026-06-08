using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Infrastructure.Automation;

namespace WinSpark.Infrastructure.Hosting;

public sealed class AutomationHostedService : IHostedService
{
    private readonly IRuleEngine _ruleEngine;
    private readonly INotificationMonitoringEngine _notificationEngine;
    private readonly DefaultRulesSeeder _rulesSeeder;
    private readonly ILogger<AutomationHostedService> _logger;

    public AutomationHostedService(
        IRuleEngine ruleEngine,
        INotificationMonitoringEngine notificationEngine,
        DefaultRulesSeeder rulesSeeder,
        ILogger<AutomationHostedService> logger)
    {
        _ruleEngine = ruleEngine;
        _notificationEngine = notificationEngine;
        _rulesSeeder = rulesSeeder;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _rulesSeeder.SeedAsync(cancellationToken).ConfigureAwait(false);
        await _notificationEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        await _ruleEngine.StartAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Automation subsystem started");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _ruleEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        await _notificationEngine.StopAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Automation subsystem stopped");
    }
}
