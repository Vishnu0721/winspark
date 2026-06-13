using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Services.WhatsApp;

/// <summary>
/// Distinguishes incoming (contact/sender) vs outgoing (our) WhatsApp bubbles from OCR.
/// </summary>
internal static class WhatsAppOcrSenderClassifier
{
    private const double IncomingLeftEdgeMax = 0.24;
    private const double OutgoingLeftEdgeThreshold = 0.38;
    private const double OutgoingCenterThreshold = 0.56;

    public static bool IsOutgoingText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.Trim().ToLowerInvariant();
        if (lower.StartsWith("you:", StringComparison.Ordinal) ||
            text.Contains('✓') ||
            text.Contains("✔", StringComparison.Ordinal))
            return true;

        if (lower.StartsWith("nen ", StringComparison.Ordinal) ||
            lower.StartsWith("nenu ", StringComparison.Ordinal) ||
            lower.Contains(" nen ", StringComparison.Ordinal))
            return true;

        if (WhatsAppOcrQualityHelper.IsLikelyUserTypedOutgoing(text))
            return true;

        return WhatsAppOcrQualityHelper.IsLikelyOurOutgoingReply(text);
    }

    public static MessageSender Classify(string? text, RecognizedTextLine? line = null, int regionWidth = 0)
    {
        if (IsOutgoingText(text))
            return MessageSender.Us;

        if (line is not null && regionWidth > 80)
        {
            if (IsIncomingBubble(line, regionWidth))
                return MessageSender.Contact;

            if (IsOutgoingBubble(line, regionWidth))
                return MessageSender.Us;
        }

        return MessageSender.Contact;
    }

    public static MessageSender ClassifyBubble(
        string? text,
        IReadOnlyList<RecognizedTextLine> lines,
        RecognizedTextLine anchor,
        int regionWidth)
    {
        if (IsOutgoingText(text))
            return MessageSender.Us;

        if (regionWidth > 80 && lines.Count > 0)
        {
            var strongIncoming = lines.Any(l => l.BoundingBox.X < regionWidth * 0.15);
            var anyOutgoing = lines.Any(l => IsOutgoingBubble(l, regionWidth));

            if (anyOutgoing && !strongIncoming)
                return MessageSender.Us;

            var incomingVotes = lines.Count(l => IsIncomingBubble(l, regionWidth));
            var outgoingVotes = lines.Count(l => IsOutgoingBubble(l, regionWidth));

            if (incomingVotes > outgoingVotes)
                return MessageSender.Contact;

            if (outgoingVotes > incomingVotes)
                return MessageSender.Us;
        }

        return Classify(text, anchor, regionWidth);
    }

    /// <summary>Incoming (white) bubbles anchor on the left — even when the bubble is wide.</summary>
    public static bool IsIncomingBubble(RecognizedTextLine line, int regionWidth)
    {
        if (regionWidth <= 0)
            return false;

        return line.BoundingBox.X < regionWidth * IncomingLeftEdgeMax;
    }

    /// <summary>Outgoing (green) bubbles anchor on the right; wide incoming bubbles must not match on right edge alone.</summary>
    public static bool IsOutgoingBubble(RecognizedTextLine line, int regionWidth)
    {
        if (regionWidth <= 0)
            return false;

        var box = line.BoundingBox;
        if (IsIncomingBubble(line, regionWidth))
            return false;

        var leftEdge = box.X;
        var rightEdge = box.X + box.Width;

        if (leftEdge >= regionWidth * OutgoingLeftEdgeThreshold)
            return true;

        if (rightEdge > regionWidth * 0.78 && leftEdge > regionWidth * 0.32)
            return true;

        var centerX = box.X + (box.Width / 2.0);
        return centerX > regionWidth * OutgoingCenterThreshold;
    }

    public static bool IsRightAlignedBubble(RecognizedTextLine line, int regionWidth) =>
        IsOutgoingBubble(line, regionWidth);
}
