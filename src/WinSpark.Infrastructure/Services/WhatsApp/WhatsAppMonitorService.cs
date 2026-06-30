using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppMonitorService : IWhatsAppMonitorService
{
    private static readonly TimeSpan FreshSessionReuseWindow = TimeSpan.FromSeconds(45);

    private readonly IConversationStateService _conversationStateService;
    private readonly IConversationTopicTracker _topicTracker;
    private readonly IQuestionTracker _questionTracker;
    private readonly ICommitmentTracker _commitmentTracker;
    private readonly ILogRepository _logRepository;
    private readonly IWhatsAppConversationSessionService _sessionService;
    private readonly WhatsAppOcrMessageExtractor _ocrExtractor;

    public event EventHandler<WhatsAppMonitorResult>? WhatsAppMessageReceived;

    public WhatsAppMonitorService(
        IConversationStateService conversationStateService,
        IConversationTopicTracker topicTracker,
        IQuestionTracker questionTracker,
        ICommitmentTracker commitmentTracker,
        ILogRepository logRepository,
        IWhatsAppConversationSessionService sessionService,
        WhatsAppOcrMessageExtractor ocrExtractor)
    {
        _conversationStateService = conversationStateService;
        _topicTracker = topicTracker;
        _questionTracker = questionTracker;
        _commitmentTracker = commitmentTracker;
        _logRepository = logRepository;
        _sessionService = sessionService;
        _ocrExtractor = ocrExtractor;
    }

    public Task<IReadOnlyList<WhatsAppMessage>> ExtractMessagesAsync(
        string? chatId = null,
        CancellationToken cancellationToken = default) =>
        ExtractMessagesCoreAsync(chatId, cancellationToken);

    public async Task<WhatsAppMonitorResult?> DetectAndProcessAsync(string? chatId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = _sessionService.Current;
        if (session?.IsCaptured == true &&
            (session.ThreadMessages.Count > 0 || session.LastMessages.Count > 0) &&
            DateTime.UtcNow - session.CaptureTimestampUtc <= FreshSessionReuseWindow)
        {
            return BuildMonitorResult(session.ThreadMessages.ToList(), ResolveChatId(chatId ?? session.ChatId));
        }

        var extraction = await _ocrExtractor.ExtractFromProcessAsync(chatId, cancellationToken).ConfigureAwait(false);
        var messages = extraction.Messages.ToList();
        if (messages.Count == 0)
            return null;

        return BuildMonitorResult(messages, ResolveChatId(chatId));
    }

    private WhatsAppMonitorResult BuildMonitorResult(IReadOnlyList<WhatsAppMessage> messages, string resolvedChatId)
    {
        var threadState = _conversationStateService.UpdateState(resolvedChatId, messages);
        var latestContact = messages.LastOrDefault(m => m.Sender == MessageSender.Contact);
        var topic = latestContact is not null ? _topicTracker.DetectTopic(latestContact.Text) : _topicTracker.CurrentTopic;
        threadState = _conversationStateService.ApplyThreadTopic(resolvedChatId, topic);
        var pending = _questionTracker.CheckUnanswered(resolvedChatId, messages, threadState.AnsweredQuestions);

        var result = new WhatsAppMonitorResult
        {
            ChatId = resolvedChatId,
            Messages = messages,
            LatestContactMessage = latestContact,
            State = new ConversationThreadState
            {
                ChatId = threadState.ChatId,
                Messages = threadState.Messages,
                LastUpdated = threadState.LastUpdated,
                OpenQuestions = threadState.OpenQuestions,
                PendingItems = threadState.PendingItems,
                ResponseDelayMinutes = threadState.ResponseDelayMinutes,
                RiskLevel = threadState.RiskLevel,
                ActiveTopic = topic,
                AnsweredQuestions = threadState.AnsweredQuestions,
                Commitments = threadState.Commitments,
                LatestContactMessage = threadState.LatestContactMessage
            },
            ActiveTopic = topic,
            PendingQuestions = pending,
            IsFollowUp = latestContact is not null && _commitmentTracker.IsFollowUp(latestContact.Text)
        };

        WhatsAppMessageReceived?.Invoke(this, result);
        return result;
    }

    private async Task<IReadOnlyList<WhatsAppMessage>> ExtractMessagesCoreAsync(
        string? chatId,
        CancellationToken cancellationToken)
    {
        try
        {
            var extraction = await _ocrExtractor.ExtractFromProcessAsync(chatId, cancellationToken).ConfigureAwait(false);
            if (extraction.IsSuccess)
            {
                await LogAsync($"OCR extracted {extraction.Messages.Count} messages via {extraction.Source}").ConfigureAwait(false);
                return extraction.Messages.ToList();
            }

            await LogAsync(extraction.Source).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await LogAsync($"Message extraction failed: {ex.Message}").ConfigureAwait(false);
        }

        return [];
    }

    private static string ResolveChatId(string? chatId) =>
        string.IsNullOrWhiteSpace(chatId) ? "WhatsApp_Default" : chatId.Trim();

    private async Task LogAsync(string message)
    {
        try
        {
            await _logRepository.InsertAsync(new LogEntity
            {
                Level = "Warning",
                Message = message,
                Source = nameof(WhatsAppMonitorService),
                TimestampUtc = DateTime.UtcNow
            }).ConfigureAwait(false);
        }
        catch
        {
            // Logging must not break extraction.
        }
    }
}

