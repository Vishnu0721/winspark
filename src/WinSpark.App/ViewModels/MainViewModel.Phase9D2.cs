using System.Diagnostics;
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
        if (SelectedApplication?.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) == true)
        {
            var win = SelectedApplicationWindows
                .Where(w => !WhatsAppWindowTitles.IsAuxiliary(w.Title))
                .OrderByDescending(w => w.IsActive)
                .ThenByDescending(w => WhatsAppWindowTitles.ScoreChatWindow(w.Title))
                .FirstOrDefault();

            win ??= SelectedWindow is not null && !WhatsAppWindowTitles.IsAuxiliary(SelectedWindow.Title)
                ? SelectedWindow
                : null;

            if (win is not null && win.Handle > 0)
                return win.Handle;
        }

        return null;
    }

    private string GetCurrentWhatsAppChatId()
    {
        if (SelectedApplication?.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) == true)
        {
            var win = SelectedWindow
                ?? SelectedApplicationWindows.FirstOrDefault(w => w.IsActive)
                ?? SelectedApplicationWindows.FirstOrDefault();
            if (win is not null && !string.IsNullOrWhiteSpace(win.Title))
            {
                var title = win.Title.Replace("- WhatsApp", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (!string.IsNullOrWhiteSpace(title))
                    return title;
            }
        }

        try
        {
            var proc = Process.GetProcessesByName("WhatsApp").FirstOrDefault();
            if (proc is not null && !string.IsNullOrWhiteSpace(proc.MainWindowTitle))
            {
                var title = proc.MainWindowTitle.Replace("- WhatsApp", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (!string.IsNullOrWhiteSpace(title))
                    return title;
            }
        }
        catch
        {
            // Process lookup is best-effort.
        }

        return string.IsNullOrWhiteSpace(WhatsAppChatName) ? "WhatsApp_Default" : WhatsAppChatName;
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
