using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Hosting;

public sealed class WhatsAppFetchRelayHostedService : IHostedService, IDisposable
{
    private readonly IWhatsAppFetchRelayService _relayService;
    private readonly WhatsAppFetchLocalMockServer _localMock;
    private readonly ILogger<WhatsAppFetchRelayHostedService> _logger;
    private Timer? _retryTimer;

    public WhatsAppFetchRelayHostedService(
        IWhatsAppFetchRelayService relayService,
        WhatsAppFetchLocalMockServer localMock,
        ILogger<WhatsAppFetchRelayHostedService> logger)
    {
        _relayService = relayService;
        _localMock = localMock;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _relayService.EnsureRelayInactiveAtStartupAsync(cancellationToken).ConfigureAwait(false);
        _retryTimer = new Timer(
            _ => _ = _relayService.ProcessTickAsync(CancellationToken.None),
            null,
            TimeSpan.FromSeconds(FetchWebhookDefaults.RetryDelaySeconds),
            TimeSpan.FromSeconds(FetchWebhookDefaults.RetryDelaySeconds));
        _logger.LogInformation("Fetch-Webhook relay hosted (per-binding timers + retry sweep)");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _retryTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        _localMock.Stop();
        _logger.LogInformation("Fetch-Webhook relay hosted service stopped");
        return Task.CompletedTask;
    }

    public void Dispose() => _retryTimer?.Dispose();
}
