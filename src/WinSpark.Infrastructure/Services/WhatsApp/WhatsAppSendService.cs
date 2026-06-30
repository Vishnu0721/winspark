using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppSendService : IWhatsAppSendService
{
    private readonly WhatsAppSendPipelineExecutor _pipeline;
    private readonly ILogRepository _logRepository;

    public string SendStatus { get; private set; } = "Ready";

    public WhatsAppSendTrace? LastSendTrace => _pipeline.LastTrace;

    public WhatsAppSendService(
        WhatsAppSendPipelineExecutor pipeline,
        ILogRepository logRepository)
    {
        _pipeline = pipeline;
        _logRepository = logRepository;
    }

    public Task<WhatsAppSendPipelineResult> InsertDraftWithTraceAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken = default) =>
        _pipeline.InsertDraftWithTraceAsync(session, text, cancellationToken);

    public Task<WhatsAppSendPipelineResult> SendWithTraceAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken = default) =>
        _pipeline.SendWithTraceAsync(session, text, cancellationToken);

    public Task<WhatsAppSendPipelineResult> SendForFetchRelayAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken = default) =>
        _pipeline.SendForFetchRelayAsync(session, text, cancellationToken);

    public async Task<WhatsAppPipelineSendResult> SendReplyAsync(
        WhatsAppConversationSession session,
        string text,
        CancellationToken cancellationToken = default)
    {
        var result = await SendWithTraceAsync(session, text, cancellationToken).ConfigureAwait(false);
        SendStatus = result.Status;

        if (result.Sent)
            await LogAsync($"Send trace OK: {result.Status}").ConfigureAwait(false);
        else
            await LogAsync($"Send failed — {result.FailureReason}: {result.Status}").ConfigureAwait(false);

        return ToPipelineResult(result);
    }

    public async Task<bool> SendReplyAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            SendStatus = "EmptyText — reply text is empty";
            return false;
        }

        SendStatus = "NoSession — use session-based send via Approve & Send";
        await LogAsync(SendStatus).ConfigureAwait(false);
        return false;
    }

    private static WhatsAppPipelineSendResult ToPipelineResult(WhatsAppSendPipelineResult result) =>
        new()
        {
            Sent = result.Sent,
            Verified = result.Verified,
            DraftInserted = result.DraftInserted,
            EnterDelivered = result.EnterDelivered,
            MessageAppeared = result.MessageAppeared,
            FailureReason = result.FailureReason,
            TraceText = result.Trace.ToDisplayText(),
            Status = result.Status
        };

    private async Task LogAsync(string message)
    {
        await _logRepository.InsertAsync(new LogEntity
        {
            Level = "Warning",
            Message = message,
            Source = nameof(WhatsAppSendService),
            TimestampUtc = DateTime.UtcNow
        }).ConfigureAwait(false);
    }
}
