using System.Threading.Channels;
using Serilog.Core;
using Serilog.Events;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.Infrastructure.Logging;

public sealed class SqliteLogSink : ILogEventSink, IDisposable
{
    private readonly ILogRepository _logRepository;
    private readonly IFormatProvider? _formatProvider;
    private readonly Channel<LogEntity> _channel;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;

    public SqliteLogSink(ILogRepository logRepository, IFormatProvider? formatProvider = null)
    {
        _logRepository = logRepository;
        _formatProvider = formatProvider;
        _channel = Channel.CreateBounded<LogEntity>(new BoundedChannelOptions(2000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _writerTask = RunWriterAsync(_cts.Token);
    }

    public void Emit(LogEvent logEvent)
    {
        if (_cts.IsCancellationRequested)
            return;

        var message = logEvent.RenderMessage(_formatProvider);
        var source = logEvent.Properties.TryGetValue("SourceContext", out var sourceValue)
            ? sourceValue.ToString().Trim('"')
            : string.Empty;

        var entity = new LogEntity
        {
            Level = logEvent.Level.ToString(),
            Message = message,
            Source = source,
            Exception = logEvent.Exception?.ToString(),
            TimestampUtc = logEvent.Timestamp.UtcDateTime
        };

        _channel.Writer.TryWrite(entity);
    }

    private async Task RunWriterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var log in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await _logRepository.InsertAsync(log, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Avoid recursive logging failures.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            _writerTask.Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Best-effort flush on shutdown.
        }

        _cts.Dispose();
    }
}
