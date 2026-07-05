using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Local mock GET API at localhost:5001/webhook/{group} — destructive read, POST to inject.
/// </summary>
public sealed class WhatsAppFetchLocalMockServer : IDisposable
{
    private readonly ILogger<WhatsAppFetchLocalMockServer> _logger;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _queues = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly object _roundRobinGate = new();
    private string[] _roundRobinGroups = [];
    private int _roundRobinIndex;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _activePort;

    public bool IsRunning { get; private set; }
    public bool IsListening => _listener is { IsListening: true };
    public int Port => _activePort;
    public string BaseUrl => $"http://localhost:{_activePort}/webhook/";

    public WhatsAppFetchLocalMockServer(ILogger<WhatsAppFetchLocalMockServer> logger) => _logger = logger;

    public void EnsureStarted(int port = FetchWebhookDefaults.MockPort)
    {
        lock (_gate)
        {
            if (IsListening && _activePort == port)
                return;

            StopCore();
            _activePort = port;

            if (TryStartListener(port))
            {
                IsRunning = true;
                _logger.LogInformation("Fetch-Webhook mock API listening on http://localhost:{Port}/", port);
                return;
            }

            IsRunning = false;
            _logger.LogError(
                "Fetch-Webhook mock API could not start on port {Port}. " +
                "Close other WinSpark instances, then restart the app.",
                port);
        }
    }

    private bool TryStartListener(int port)
    {
        var prefixes = new[]
        {
            $"http://127.0.0.1:{port}/",
            $"http://localhost:{port}/"
        };

        foreach (var prefix in prefixes)
        {
            var listener = new HttpListener();
            try
            {
                listener.Prefixes.Add(prefix);
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();
                _loop = Task.Run(() => ListenLoopAsync(_cts.Token));
                return true;
            }
            catch (HttpListenerException ex)
            {
                _logger.LogDebug(ex, "Mock API could not bind {Prefix}", prefix);
                try { listener.Close(); } catch { /* ignore */ }
            }
        }

        return false;
    }

    public int GetQueuedCount(string groupName) =>
        _queues.TryGetValue(NormalizeGroup(groupName), out var q) ? q.Count : 0;

    /// <summary>In-process dequeue for localhost poll — avoids HTTP loopback missing the in-memory queue.</summary>
    public string? TryDequeueMessage(string groupName)
    {
        var msg = DequeueForGroup(groupName);
        return string.IsNullOrWhiteSpace(msg) ? null : msg;
    }

    public int TotalQueuedCount() => _queues.Values.Sum(q => q.Count);

    public void InjectMessage(string groupName, string message)
    {
        var trimmed = message.Trim();
        if (trimmed.Length == 0 || string.IsNullOrWhiteSpace(groupName))
            return;

        var key = NormalizeGroup(groupName);
        var queue = _queues.GetOrAdd(key, _ => new ConcurrentQueue<string>());
        var payload = trimmed.StartsWith('{')
            ? trimmed
            : "{\"message\":\"" + EscapeJson(trimmed) + "\"}";
        queue.Enqueue(payload);
    }

    /// <summary>Enabled bindings in add order — updated by relay service on sync.</summary>
    public void ConfigureRoundRobinGroups(IReadOnlyList<string> groupNames)
    {
        var ordered = groupNames
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Select(g => g.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        lock (_roundRobinGate)
        {
            _roundRobinGroups = ordered;
            if (_roundRobinIndex >= _roundRobinGroups.Length)
                _roundRobinIndex = 0;
        }
    }

    public IReadOnlyList<string> GetRoundRobinGroups()
    {
        lock (_roundRobinGate)
            return _roundRobinGroups.ToArray();
    }

    /// <summary>Queue one message to the next group in round-robin order. Returns target group or null if none configured.</summary>
    public string? InjectMessageRoundRobin(string message)
    {
        var trimmed = message.Trim();
        if (trimmed.Length == 0)
            return null;

        string targetGroup;
        lock (_roundRobinGate)
        {
            if (_roundRobinGroups.Length == 0)
                return null;

            targetGroup = _roundRobinGroups[_roundRobinIndex];
            _roundRobinIndex = (_roundRobinIndex + 1) % _roundRobinGroups.Length;
        }

        InjectMessage(targetGroup, trimmed);
        return targetGroup;
    }

    public int InjectMessagesRoundRobin(IEnumerable<string> messages)
    {
        var count = 0;
        foreach (var message in messages)
        {
            if (string.IsNullOrWhiteSpace(message))
                continue;
            if (InjectMessageRoundRobin(message) is not null)
                count++;
        }

        return count;
    }

    public int InjectMessages(string groupName, IEnumerable<string> messages)
    {
        var count = 0;
        foreach (var message in messages)
        {
            if (string.IsNullOrWhiteSpace(message))
                continue;
            InjectMessage(groupName, message);
            count++;
        }

        return count;
    }

    public bool HasPendingMessage(string groupName) =>
        _queues.TryGetValue(NormalizeGroup(groupName), out var q) && !q.IsEmpty;

    public void Stop()
    {
        lock (_gate)
            StopCore();
    }

    private void StopCore()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _listener?.Stop(); } catch { /* ignore */ }
        try { _listener?.Close(); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _loop = null;
        IsRunning = false;
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener is { IsListening: true })
        {
            HttpListenerContext? ctx = null;
            try
            {
                ctx = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                await HandleRequestAsync(ctx).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Mock API listener tick failed");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url?.AbsolutePath.Trim('/') ?? string.Empty;
        var method = ctx.Request.HttpMethod.ToUpperInvariant();
        string body;
        int code = 200;

        try
        {
            if (path.Equals("api/status", StringComparison.OrdinalIgnoreCase))
            {
                var queuedGroups = _queues
                    .Where(kvp => !kvp.Value.IsEmpty)
                    .Select(kvp => $"\"{EscapeJson(kvp.Key)}\":{kvp.Value.Count}");
                var roundRobin = GetRoundRobinGroups();
                var orderList = string.Join(",", roundRobin.Select(g => $"\"{EscapeJson(g)}\""));
                body =
                    $"{{\"port\":{_activePort},\"sharedInject\":true,\"roundRobinOrder\":[{orderList}]," +
                    $"\"queued\":{TotalQueuedCount()},\"groups\":{{{string.Join(",", queuedGroups)}}}}}";
            }
            else if (path.Equals("api/inject-batch", StringComparison.OrdinalIgnoreCase))
            {
                if (method != "POST")
                {
                    body = "{\"error\":\"use POST\"}";
                    code = 405;
                }
                else
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    var lines = posted
                        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(l => l.Length > 0);
                    var added = InjectMessagesRoundRobin(lines);
                    body = BuildRoundRobinInjectResponse(added, null);
                    if (added == 0)
                    {
                        body = "{\"error\":\"no enabled group bindings — add bindings in WinSpark first\"}";
                        code = 400;
                    }
                    else
                    {
                        _logger.LogInformation("Mock API shared batch queued {Added} message(s) round-robin", added);
                    }
                }
            }
            else if (path.StartsWith("api/inject-batch/", StringComparison.OrdinalIgnoreCase))
            {
                var groupSegment = path["api/inject-batch/".Length..];
                var groupName = Uri.UnescapeDataString(groupSegment);
                if (method != "POST")
                {
                    body = "{\"error\":\"use POST\"}";
                    code = 405;
                }
                else
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    var lines = posted
                        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(l => l.Length > 0);
                    var added = InjectMessages(groupName, lines);
                    var queued = GetQueuedCount(groupName);
                    _logger.LogInformation("Mock API batch queued {Added} for {Group} (pending: {Count})", added, groupName, queued);
                    body = $"{{\"ok\":true,\"added\":{added},\"queued\":{queued}}}";
                }
            }
            else if (path.Equals("api/inject", StringComparison.OrdinalIgnoreCase))
            {
                if (method != "POST")
                {
                    body = "{\"error\":\"use POST\"}";
                    code = 405;
                }
                else
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(posted))
                    {
                        body = "{\"error\":\"empty body\"}";
                        code = 400;
                    }
                    else
                    {
                        var targetGroup = InjectMessageRoundRobin(posted);
                        if (targetGroup is null)
                        {
                            body = "{\"error\":\"no enabled group bindings — add bindings in WinSpark first\"}";
                            code = 400;
                        }
                        else
                        {
                            var queued = GetQueuedCount(targetGroup);
                            _logger.LogInformation(
                                "Mock API shared inject queued message for {Group} round-robin (pending: {Count})",
                                targetGroup,
                                queued);
                            body = BuildRoundRobinInjectResponse(1, targetGroup);
                        }
                    }
                }
            }
            else if (path.StartsWith("api/inject/", StringComparison.OrdinalIgnoreCase))
            {
                var groupSegment = path["api/inject/".Length..];
                var groupName = Uri.UnescapeDataString(groupSegment);
                if (method != "POST")
                {
                    body = "{\"error\":\"use POST\"}";
                    code = 405;
                }
                else
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(posted))
                    {
                        body = "{\"error\":\"empty body\"}";
                        code = 400;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(groupName))
                        {
                            var targetGroup = InjectMessageRoundRobin(posted);
                            if (targetGroup is null)
                            {
                                body = "{\"error\":\"no enabled group bindings — add bindings in WinSpark first\"}";
                                code = 400;
                            }
                            else
                            {
                                _logger.LogInformation(
                                    "Mock API shared inject (trailing slash) queued for {Group} round-robin",
                                    targetGroup);
                                body = BuildRoundRobinInjectResponse(1, targetGroup);
                            }
                        }
                        else
                        {
                            InjectMessage(groupName, posted);
                            var queued = GetQueuedCount(groupName);
                            _logger.LogInformation("Mock API queued message for {Group} (pending: {Count})", groupName, queued);
                            body = $"{{\"ok\":true,\"group\":\"{EscapeJson(groupName)}\",\"queued\":{queued}}}";
                        }
                    }
                }
            }
            else if (path.StartsWith("api/queue/", StringComparison.OrdinalIgnoreCase))
            {
                var groupSegment = path["api/queue/".Length..];
                var groupName = Uri.UnescapeDataString(groupSegment);
                var queued = GetQueuedCount(groupName);
                body = $"{{\"group\":\"{EscapeJson(groupName)}\",\"queued\":{queued}}}";
            }
            else if (path.StartsWith("webhook/", StringComparison.OrdinalIgnoreCase))
            {
                var groupSegment = path["webhook/".Length..];
                var groupName = Uri.UnescapeDataString(groupSegment);

                if (method == "POST")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(posted))
                    {
                        body = "{\"error\":\"empty body\"}";
                        code = 400;
                    }
                    else
                    {
                        InjectMessage(groupName, posted);
                        var queued = GetQueuedCount(groupName);
                        _logger.LogInformation("Mock API POST webhook/{Group} (pending: {Count})", groupName, queued);
                        body = $"{{\"ok\":true,\"queued\":{queued}}}";
                    }
                }
                else
                {
                    body = DequeueForGroup(groupName);
                }
            }
            else if (path.Equals("api/message", StringComparison.OrdinalIgnoreCase))
            {
                if (method == "POST")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var posted = await reader.ReadToEndAsync().ConfigureAwait(false);
                    var targetGroup = InjectMessageRoundRobin(posted);
                    if (targetGroup is null)
                    {
                        body = "{\"error\":\"no enabled group bindings — add bindings in WinSpark first\"}";
                        code = 400;
                    }
                    else
                        body = BuildRoundRobinInjectResponse(1, targetGroup);
                }
                else
                {
                    body = DequeueRoundRobinPoll();
                }
            }
            else
            {
                var hint = path.Equals("api/inject", StringComparison.OrdinalIgnoreCase) ||
                           path.Equals("api/inject-batch", StringComparison.OrdinalIgnoreCase)
                    ? ",\"hint\":\"close all WinSpark windows, rebuild, and restart — shared /api/inject needs the latest build\""
                    : string.Empty;
                body = $"{{\"error\":\"not found\"{hint}}}";
                code = 404;
            }
        }
        catch (Exception ex)
        {
            body = "{\"error\":\"" + EscapeJson(ex.Message) + "\"}";
            code = 500;
        }

        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        ctx.Response.Close();
    }

    private string DequeueForGroup(string groupName)
    {
        var key = NormalizeGroup(groupName);
        if (_queues.TryGetValue(key, out var queue) && queue.TryDequeue(out var msg))
            return msg;

        return string.Empty;
    }

    private string DequeueRoundRobinPoll()
    {
        string[] groups;
        lock (_roundRobinGate)
            groups = _roundRobinGroups.ToArray();

        foreach (var group in groups)
        {
            var msg = DequeueForGroup(group);
            if (!string.IsNullOrWhiteSpace(msg))
                return msg;
        }

        return string.Empty;
    }

    private string BuildRoundRobinInjectResponse(int added, string? lastGroup)
    {
        var groups = GetRoundRobinGroups();
        var groupList = string.Join(",", groups.Select(g => $"\"{EscapeJson(g)}\""));
        var queuedParts = groups.Select(g => $"\"{EscapeJson(g)}\":{GetQueuedCount(g)}");
        var last = lastGroup is null ? "null" : $"\"{EscapeJson(lastGroup)}\"";
        return $"{{\"ok\":true,\"mode\":\"round-robin\",\"added\":{added},\"group\":{last},\"order\":[{groupList}],\"queued\":{{{string.Join(",", queuedParts)}}}}}";
    }

    private static string NormalizeGroup(string groupName) => groupName.Trim();

    private static string EscapeJson(string value)
    {
        var serialized = JsonSerializer.Serialize(value);
        return serialized.Length >= 2 ? serialized[1..^1] : serialized;
    }

    public void Dispose() => Stop();
}
