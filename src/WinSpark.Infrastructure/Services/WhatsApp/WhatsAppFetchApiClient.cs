using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppFetchApiClient : IWhatsAppFetchApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly FetchWebhookResponseParser _parser;
    private readonly ILogger<WhatsAppFetchApiClient> _logger;

    public WhatsAppFetchApiClient(
        IHttpClientFactory httpClientFactory,
        FetchWebhookResponseParser parser,
        ILogger<WhatsAppFetchApiClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _parser = parser;
        _logger = logger;
    }

    public async Task<WhatsAppFetchApiResult> FetchAsync(string fetchUrl, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fetchUrl))
            return WhatsAppFetchApiResult.Failed("Fetch URL is empty.");

        var pollUrl = fetchUrl.Trim();
        if (!FetchWebhookUrlNormalizer.TryValidatePollUrl(pollUrl, out var urlError))
            return WhatsAppFetchApiResult.Failed(urlError);

        try
        {
            var client = _httpClientFactory.CreateClient("FetchWebhook");
            using var request = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return WhatsAppFetchApiResult.Failed(
                    $"HTTP {(int)response.StatusCode}: {Truncate(body, 200)}");
            }

            var parsed = _parser.Parse((int)response.StatusCode, body);
            if (parsed.IsError)
                return WhatsAppFetchApiResult.Failed(parsed.ErrorMessage ?? "Parse error");

            if (!parsed.HasMessage || string.IsNullOrWhiteSpace(parsed.MessageText))
                return WhatsAppFetchApiResult.Blank(parsed.ParseStrategy);

            return WhatsAppFetchApiResult.WithMessage(
                parsed.MessageText.Trim(),
                parsed.ExternalId,
                parsed.ParseStrategy);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fetch-Webhook GET failed for {Url}", fetchUrl);
            return WhatsAppFetchApiResult.Failed(ex.Message);
        }
    }

    public async Task<WebhookProbeResult> ProbeAsync(string fetchUrl, string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fetchUrl))
            return WebhookProbeResult.Failed(0, "Webhook URL is empty.");

        var pollUrl = fetchUrl.Trim();
        if (!FetchWebhookUrlNormalizer.TryValidatePollUrl(pollUrl, out var urlError))
            return WebhookProbeResult.Failed(0, urlError);

        try
        {
            var client = _httpClientFactory.CreateClient("FetchWebhook");
            using var request = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                return WebhookProbeResult.Failed(
                    status,
                    $"HTTP {status}: {Truncate(body, 120)}");
            }

            return WebhookProbeResult.Ok(status, $"HTTP {status} OK");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fetch-Webhook probe failed for {Url}", fetchUrl);
            return WebhookProbeResult.Failed(0, ex.Message);
        }
    }

    internal static WhatsAppFetchApiResult ParseBody(string body) =>
        new FetchWebhookResponseParser().Parse(200, body) switch
        {
            { IsError: true } e => WhatsAppFetchApiResult.Failed(e.ErrorMessage ?? "Parse error"),
            { HasMessage: true } m when !string.IsNullOrWhiteSpace(m.MessageText) =>
                WhatsAppFetchApiResult.WithMessage(m.MessageText!, m.ExternalId, m.ParseStrategy),
            var blank => WhatsAppFetchApiResult.Blank(blank.ParseStrategy)
        };

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
