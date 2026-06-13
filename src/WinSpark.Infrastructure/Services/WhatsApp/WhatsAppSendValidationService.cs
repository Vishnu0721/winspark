using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppSendValidationService : IWhatsAppSendValidationService
{
    private readonly IWhatsAppConversationSessionService _sessionService;
    private readonly WhatsAppSendPipelineExecutor _pipeline;

    public WhatsAppSendValidationService(
        IWhatsAppConversationSessionService sessionService,
        WhatsAppSendPipelineExecutor pipeline)
    {
        _sessionService = sessionService;
        _pipeline = pipeline;
    }

    public WhatsAppSendTrace? LastTrace => _pipeline.LastTrace;

    public async Task<WhatsAppSendValidationResult> ValidateSendPipelineAsync(
        CancellationToken cancellationToken = default)
    {
        var session = _sessionService.Current;
        if (session is null || session.WindowHandle <= 0)
        {
            return new WhatsAppSendValidationResult
            {
                Success = false,
                FailureReason = WhatsAppSendFailureReason.NoSession,
                StatusMessage = "NoSession — run Analyze Conversation or Validate Message Capture first"
            };
        }

        var (valid, reason) = _sessionService.TryRevalidate();
        if (!valid)
        {
            return new WhatsAppSendValidationResult
            {
                Success = false,
                FailureReason = WhatsAppSendFailureReason.NoSession,
                StatusMessage = reason
            };
        }

        var testText = $"WinSpark send validation {DateTime.Now:HHmmss}";
        var result = await _pipeline.SendWithTraceAsync(session, testText, cancellationToken).ConfigureAwait(false);

        return new WhatsAppSendValidationResult
        {
            Success = result.FailureReason == WhatsAppSendFailureReason.None && result.EnterDelivered,
            FailureReason = result.FailureReason,
            StatusMessage = result.Status,
            Trace = result.Trace
        };
    }
}
