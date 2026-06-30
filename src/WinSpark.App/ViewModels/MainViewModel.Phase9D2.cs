using System.Diagnostics;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IWhatsAppMonitorService _whatsAppMonitor = null!;
    private IWhatsAppSendService _whatsAppSendService = null!;
    private ICommitmentTracker _commitmentTracker = null!;
    private IConversationTopicTracker _topicTracker = null!;
    private IConversationStateService _conversationStateService = null!;

    private void InitializePhase9D2(
        IWhatsAppMonitorService whatsAppMonitor,
        IWhatsAppSendService whatsAppSendService,
        ICommitmentTracker commitmentTracker,
        IConversationTopicTracker topicTracker,
        IConversationStateService conversationStateService)
    {
        _whatsAppMonitor = whatsAppMonitor;
        _whatsAppSendService = whatsAppSendService;
        _commitmentTracker = commitmentTracker;
        _topicTracker = topicTracker;
        _conversationStateService = conversationStateService;
        _whatsAppMonitor.WhatsAppMessageReceived += OnWhatsAppMessageReceived;
    }

    private void OnWhatsAppMessageReceived(object? sender, WhatsAppMonitorResult result) =>
        _ = _dispatcher.InvokeAsync(() => ApplyMonitorResult(result));

    private void ApplyMonitorResult(WhatsAppMonitorResult result)
    {
        WhatsAppChatName = result.ChatId;
        WhatsAppActiveTopic = result.ActiveTopic;
        WhatsAppLatestMessage = result.LatestContactMessage?.Text ?? result.State.LatestContactMessage;
        WhatsAppConversationHealth =
            $"Risk: {result.State.RiskLevel} | Pending: {result.State.PendingItems} | Open questions: {result.State.OpenQuestions} | Delay: {result.State.ResponseDelayMinutes}m";
        WhatsAppConversationState = BuildThreadStateDisplay(result.State);
    }

    private void RefreshBindingsFromThreadState(string chatId)
    {
        var thread = _conversationStateService.GetOrCreate(chatId);
        if (thread.Messages.Count == 0 && string.IsNullOrWhiteSpace(thread.LatestContactMessage))
            return;

        WhatsAppActiveTopic = string.IsNullOrWhiteSpace(thread.ActiveTopic) ? _topicTracker.CurrentTopic : thread.ActiveTopic;
        WhatsAppLatestMessage = thread.LatestContactMessage;
        WhatsAppConversationHealth =
            $"Risk: {thread.RiskLevel} | Pending: {thread.PendingItems} | Open questions: {thread.OpenQuestions} | Delay: {thread.ResponseDelayMinutes}m";
        WhatsAppConversationState = BuildThreadStateDisplay(thread);
    }

    private long? ResolveSelectedWhatsAppHandle()
    {
        var handle = ResolveWhatsAppHandleForOperations();
        return handle > 0 ? handle : null;
    }

    private string GetCurrentWhatsAppChatId()
    {
        var handle = ResolveWhatsAppHandleForOperations();
        if (handle > 0)
        {
            var fromHandle = ResolveOpenChatName(handle);
            if (!string.IsNullOrWhiteSpace(fromHandle))
                return fromHandle;
        }

        if (SelectedWindow is not null &&
            IsWhatsAppObservationTarget(SelectedWindow.ProcessName, SelectedWindow.Title))
        {
            var fromSelected = ParseChatNameFromWhatsAppTitle(SelectedWindow.Title);
            if (!string.IsNullOrWhiteSpace(fromSelected))
                return fromSelected;
        }

        foreach (var window in SelectedApplicationWindows
                     .Where(w => IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                     .OrderByDescending(w => w.IsActive)
                     .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title)))
        {
            var fromWindow = ParseChatNameFromWhatsAppTitle(window.Title);
            if (!string.IsNullOrWhiteSpace(fromWindow))
                return fromWindow;
        }

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is not null)
        {
            foreach (var window in snapshot.Windows
                         .Where(w => IsWhatsAppObservationTarget(w.ProcessName, w.Title))
                         .OrderByDescending(w => w.IsActive)
                         .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title)))
            {
                var fromDiscovery = ParseChatNameFromWhatsAppTitle(window.Title);
                if (!string.IsNullOrWhiteSpace(fromDiscovery))
                    return fromDiscovery;
            }
        }

        try
        {
            foreach (var name in WhatsAppProcessHelper.DesktopProcessNames)
            {
                var proc = Process.GetProcessesByName(name).FirstOrDefault();
                if (proc is null || string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                    continue;

                var fromProcess = ParseChatNameFromWhatsAppTitle(proc.MainWindowTitle);
                if (!string.IsNullOrWhiteSpace(fromProcess))
                    return fromProcess;
            }
        }
        catch
        {
            // Process lookup is best-effort.
        }

        return string.IsNullOrWhiteSpace(WhatsAppChatName) ? "WhatsApp_Default" : WhatsAppChatName;
    }

    private static string? ParseChatNameFromWhatsAppTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var chat = CommunicationWindowParser.ExtractConversationTitle(title, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(chat) || chat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            return null;

        return chat;
    }

    private static string BuildThreadStateDisplay(ConversationThreadState state)
    {
        var lines = new List<string> { $"Active topic: {state.ActiveTopic}" };
        if (state.OpenQuestions > 0)
            lines.Add($"Open questions: {state.OpenQuestions}");
        if (state.Commitments.Count > 0)
            lines.Add("Commitments: " + string.Join("; ", state.Commitments.Where(c => c.Status == CommitmentStatus.Open).Select(c => c.Promise)));
        return string.Join("\n", lines);
    }
}
