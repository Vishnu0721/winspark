using System.Text;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Services.WhatsApp;

internal static class WhatsAppMessageSelectionTrace
{
    public static string Format(
        IReadOnlyList<WhatsAppMessage> orderedThread,
        string selectedLatest,
        string? alternateLatest = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("── Ordered Thread ──");

        if (orderedThread.Count == 0)
        {
            sb.AppendLine("(empty)");
        }
        else
        {
            for (var i = 0; i < orderedThread.Count; i++)
            {
                var message = orderedThread[i];
                var role = message.Sender == MessageSender.Us ? "Assistant" : "Contact";
                sb.AppendLine($"[{i}] {role}: {message.Text}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("Latest Incoming Selected:");
        sb.AppendLine(string.IsNullOrWhiteSpace(selectedLatest) ? "(empty)" : selectedLatest);

        var threadLatest = WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(orderedThread);
        if (!string.IsNullOrWhiteSpace(alternateLatest) &&
            !string.Equals(alternateLatest.Trim(), selectedLatest.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine();
            sb.AppendLine("LatestMessageMismatch");
            sb.AppendLine($"Alternate pick: {alternateLatest}");
        }
        else if (!string.IsNullOrWhiteSpace(threadLatest) &&
                 !string.Equals(threadLatest.Trim(), selectedLatest.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine();
            sb.AppendLine("LatestMessageMismatch");
            sb.AppendLine($"Thread last Contact: {threadLatest}");
        }

        return sb.ToString();
    }
}
