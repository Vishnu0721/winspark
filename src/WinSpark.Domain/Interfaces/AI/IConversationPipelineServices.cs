using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.AI;

public interface ICommitmentTracker
{
    void MarkCommitmentIfDetected(string replyText, string chatId);
    bool IsFollowUp(string messageText);
    IReadOnlyList<TrackedCommitment> GetOpen(string chatId);
    void Complete(string chatId, string commitmentText);
}

public interface IConversationTopicTracker
{
    string CurrentTopic { get; }
    string DetectTopic(string messageText);
}

public interface IQuestionTracker
{
    IReadOnlyList<string> CheckUnanswered(string chatId, IReadOnlyList<WhatsAppMessage> messages, IReadOnlyList<string> answeredQuestions);
    void MarkAnswered(string chatId, string questionText);
    IReadOnlyList<string> GetPending(string chatId);
}

public interface IWhatsAppMonitorService
{
    event EventHandler<WhatsAppMonitorResult>? WhatsAppMessageReceived;
    Task<IReadOnlyList<WhatsAppMessage>> ExtractMessagesAsync(string? chatId = null, CancellationToken cancellationToken = default);
    Task<WhatsAppMonitorResult?> DetectAndProcessAsync(string? chatId = null, CancellationToken cancellationToken = default);
}

public interface IWhatsAppSendService
{
    string SendStatus { get; }
    WhatsAppSendTrace? LastSendTrace { get; }
    Task<bool> SendReplyAsync(string text, CancellationToken cancellationToken = default);
    Task<WhatsAppPipelineSendResult> SendReplyAsync(WhatsAppConversationSession session, string text, CancellationToken cancellationToken = default);
    Task<WhatsAppSendPipelineResult> InsertDraftWithTraceAsync(WhatsAppConversationSession session, string text, CancellationToken cancellationToken = default);
    Task<WhatsAppSendPipelineResult> SendWithTraceAsync(WhatsAppConversationSession session, string text, CancellationToken cancellationToken = default);
    Task<WhatsAppSendPipelineResult> SendForFetchRelayAsync(WhatsAppConversationSession session, string text, CancellationToken cancellationToken = default);
}

public interface IWhatsAppSendValidationService
{
    WhatsAppSendTrace? LastTrace { get; }
    Task<WhatsAppSendValidationResult> ValidateSendPipelineAsync(CancellationToken cancellationToken = default);
}

public interface IWhatsAppConversationSessionService
{
    WhatsAppConversationSession? Current { get; }
    void Set(WhatsAppConversationSession session);
    void UpdateGeneratedReply(string reply);
    (bool Valid, string Reason) TryRevalidate();
    (bool Valid, string Reason) TryRevalidateChat(ChatFingerprint? currentFingerprint);
}

public interface IWhatsAppConversationPipelineService
{
    Task<WhatsAppConversationSession?> CaptureConversationAsync(
        string? chatId = null,
        long? windowHandle = null,
        CancellationToken cancellationToken = default,
        bool useCachedCaptureIfFresh = true);
    Task<WhatsAppPipelineStepResult> InsertDraftAsync(string text, CancellationToken cancellationToken = default);
    Task<WhatsAppPipelineSendResult> ApproveAndSendAsync(string text, CancellationToken cancellationToken = default);
    Task<WhatsAppE2EPipelineResult> RunEndToEndTestAsync(string? chatId = null, CancellationToken cancellationToken = default);
}

public interface IWhatsAppCaptureValidationService
{
    WhatsAppCaptureTrace? LastTrace { get; }
    Task<WhatsAppCaptureValidationResult> ValidateCaptureAsync(long? windowHandle = null, CancellationToken cancellationToken = default);
}
