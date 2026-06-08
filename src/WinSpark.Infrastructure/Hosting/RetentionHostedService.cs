using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Services;

namespace WinSpark.Infrastructure.Hosting;

public sealed class RetentionHostedService : BackgroundService
{
    private readonly IRetentionService _retentionService;
    private readonly ILogger<RetentionHostedService> _logger;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    public RetentionHostedService(IRetentionService retentionService, ILogger<RetentionHostedService> logger)
    {
        _retentionService = retentionService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _retentionService.ApplyRetentionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Retention job failed");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
