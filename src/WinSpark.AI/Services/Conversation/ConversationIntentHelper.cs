using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Services.Conversation;

internal static class ConversationIntentHelper
{
    public static string ClassifyIntent(string message, IReadOnlyList<ExtractedConversationAction> actions)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Information";

        var msg = message.ToLowerInvariant();

        if (IsGreeting(msg))
            return "Greeting";
        if (msg.Contains("confirmed", StringComparison.Ordinal) && msg.Contains("meeting", StringComparison.Ordinal))
            return "Information";
        if ((msg.Contains("invoice", StringComparison.Ordinal) || msg.Contains("bill", StringComparison.Ordinal)) &&
            (msg.Contains("paid", StringComparison.Ordinal) || msg.Contains("thank", StringComparison.Ordinal)))
            return "Information";
        if (msg.Contains("follow up", StringComparison.Ordinal) || msg.Contains("following up", StringComparison.Ordinal) ||
            msg.Contains("checking in", StringComparison.Ordinal) ||
            msg.Contains("any update", StringComparison.Ordinal) || msg.Contains("any news", StringComparison.Ordinal) ||
            msg.StartsWith("status", StringComparison.Ordinal) || msg.Contains("status on", StringComparison.Ordinal) ||
            msg.Contains("reminder", StringComparison.Ordinal))
            return "FollowUp";
        if (msg.Contains("issue", StringComparison.Ordinal) || msg.Contains("problem", StringComparison.Ordinal) ||
            msg.Contains("broken", StringComparison.Ordinal) || msg.Contains("not working", StringComparison.Ordinal) ||
            msg.Contains("error", StringComparison.Ordinal) ||
            (msg.Contains("help", StringComparison.Ordinal) &&
             (msg.Contains("with", StringComparison.Ordinal) || msg.Contains("need", StringComparison.Ordinal))))
            return "Support";
        if (actions.Any(a => a.ActionType.Equals("Invoice", StringComparison.OrdinalIgnoreCase)) ||
            msg.Contains("invoice", StringComparison.Ordinal) ||
            msg.Contains("bill", StringComparison.Ordinal) ||
            msg.Contains("receipt", StringComparison.Ordinal) ||
            (msg.Contains("payment", StringComparison.Ordinal) && !msg.Contains("problem", StringComparison.Ordinal)))
            return "Invoice";
        if (actions.Any(a => a.ActionType.Equals("Meeting", StringComparison.OrdinalIgnoreCase)) ||
            msg.Contains("meeting", StringComparison.Ordinal) ||
            msg.Contains("meet ", StringComparison.Ordinal) ||
            msg.Contains(" meet", StringComparison.Ordinal) ||
            msg.Contains("schedule", StringComparison.Ordinal) ||
            msg.Contains("calendar", StringComparison.Ordinal) ||
            msg.Contains("sync", StringComparison.Ordinal) ||
            msg.Contains("reschedule", StringComparison.Ordinal) ||
            (msg.Contains("tomorrow", StringComparison.Ordinal) && msg.Contains('?')))
            return "Meeting";
        if (msg.Contains("can you", StringComparison.Ordinal) || msg.Contains("could you", StringComparison.Ordinal))
            return "Request";
        if (msg.Contains("report", StringComparison.Ordinal) ||
            msg.Contains("review", StringComparison.Ordinal))
            return "Task";
        if (actions.Any(a => a.ActionType.Equals("Task", StringComparison.OrdinalIgnoreCase)) ||
            msg.Contains("send", StringComparison.Ordinal) ||
            msg.Contains("upload", StringComparison.Ordinal) ||
            msg.Contains("complete", StringComparison.Ordinal) ||
            msg.Contains("update", StringComparison.Ordinal) ||
            msg.Contains("share", StringComparison.Ordinal) ||
            msg.Contains("prepare", StringComparison.Ordinal) ||
            msg.Contains("by ", StringComparison.Ordinal) ||
            msg.Contains("please", StringComparison.Ordinal))
            return "Task";
        if (msg.Contains('?') || msg.StartsWith("when ", StringComparison.Ordinal) ||
            msg.StartsWith("what time", StringComparison.Ordinal) || msg.Contains("available", StringComparison.Ordinal))
            return "Question";

        return "Information";
    }

    public static string IntentReplyGuidance(string intent) => intent switch
    {
        "Question" => "Answer the specific question directly. Reference details from the incoming message.",
        "Meeting" => "Propose times or ask what time works. Reference meeting topic from the message.",
        "Invoice" => "Acknowledge the invoice request and state you will send it. Mention invoice if present in message.",
        "Task" => "Acknowledge the specific task and any deadline mentioned in the message.",
        "Greeting" => "Respond with a warm greeting. Mirror the tone of the incoming greeting.",
        "Request" => "Address the specific request. Do not use generic acknowledgements.",
        "FollowUp" => "Reference the prior commitment or topic. Do not use generic acknowledgements.",
        "Support" => "Acknowledge the issue and offer concrete next steps.",
        _ => "Respond specifically to the message content. Reference key nouns from the incoming message."
    };

    private static bool IsGreeting(string msg)
    {
        var normalized = msg.Trim().TrimEnd('.', '!', '?');
        var lower = normalized.ToLowerInvariant();
        return lower is "hi" or "hello" or "hey" or "good morning" or "good afternoon" or "good evening" ||
               lower.Contains("how are you", StringComparison.Ordinal) ||
               lower.Contains("how is your day", StringComparison.Ordinal) ||
               lower.Contains("how's your day", StringComparison.Ordinal) ||
               lower.StartsWith("hi ", StringComparison.Ordinal) ||
               lower.StartsWith("hello ", StringComparison.Ordinal) ||
               lower.StartsWith("hey ", StringComparison.Ordinal) ||
               lower.StartsWith("good morning", StringComparison.Ordinal) ||
               lower.StartsWith("good afternoon", StringComparison.Ordinal) ||
               lower.StartsWith("good evening", StringComparison.Ordinal);
    }
}
