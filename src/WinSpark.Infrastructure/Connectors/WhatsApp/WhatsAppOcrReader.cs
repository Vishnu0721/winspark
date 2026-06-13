using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services.WhatsApp;
using WinSpark.Infrastructure.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppOcrReader : IWhatsAppOcrReader
{
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;

    public WhatsAppOcrReader(
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout)
    {
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
    }

    public async Task<WhatsAppConversationContext> ReadConversationAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var messageCapture = await _capture.CaptureAreaAsync(window.Handle, WindowCaptureArea.MessageArea, cancellationToken).ConfigureAwait(false);
        var headerCapture = await _capture.CaptureAreaAsync(window.Handle, WindowCaptureArea.ChatHeader, cancellationToken).ConfigureAwait(false);
        return await BuildContextAsync(window.Handle, headerCapture, messageCapture, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WhatsAppConversationContext> ReadFromCaptureAsync(WindowCapture capture, CancellationToken cancellationToken = default)
    {
        var ocr = await ExtractWithCacheAsync(capture, "inline", cancellationToken).ConfigureAwait(false);
        return ToContext(WhatsAppMessageParser.Parse(ocr.Text, ocr.Confidence), ocr.Text);
    }

    private async Task<WhatsAppConversationContext> BuildContextAsync(
        long handle,
        WindowCapture header,
        WindowCapture messages,
        CancellationToken cancellationToken)
    {
        var headerOcr = await ExtractWithCacheAsync(header, "header", cancellationToken).ConfigureAwait(false);
        var messageOcr = await ExtractWithCacheAsync(messages, "messages", cancellationToken).ConfigureAwait(false);

        var chatName = WhatsAppMessageParser.ExtractChatName(headerOcr.Text);
        var layout = _layout.GetLayout(header.Metadata.WindowWidth, header.Metadata.WindowHeight);
        var regionWidth = layout.Regions.TryGetValue("MessageArea", out var msgRegion) && msgRegion.Width > 0
            ? msgRegion.Width
            : header.Metadata.WindowWidth;
        var parsedMessages = WhatsAppOcrTextNormalizer.ExtractMessagesFromOcr(messageOcr, regionWidth);
        var cleanedLines = WhatsAppOcrTextNormalizer.NormalizeMonolithic(messageOcr.Text);
        var visible = BuildVisibleMessages(parsedMessages, cleanedLines);
        var latestContact = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(messageOcr.Text, messageOcr, regionWidth);
        if (string.IsNullOrWhiteSpace(latestContact))
            latestContact = WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(parsedMessages);
        if (string.IsNullOrWhiteSpace(latestContact))
            latestContact = string.Empty;

        WhatsAppOperationTrace.Instance.LastOcrConfidence = (headerOcr.Confidence + messageOcr.Confidence) / 2.0;
        WhatsAppOperationTrace.Instance.LastRegionConfidence = layout.OverallConfidence;

        return new WhatsAppConversationContext
        {
            ChatName = chatName,
            LatestMessage = latestContact,
            VisibleMessages = visible,
            Timestamps = [],
            SenderNames = [],
            Confidence = (messageOcr.Confidence + layout.OverallConfidence) / 2.0,
            Source = "OCR",
            RawOcrText = cleanedLines
        };
    }

    private async Task<OcrExtractionResult> ExtractWithCacheAsync(WindowCapture capture, string area, CancellationToken cancellationToken)
    {
        var key = OcrSnapshotCache.BuildKey(capture.WindowHandle, capture.Metadata.WindowWidth, capture.Metadata.WindowHeight, area);
        if (OcrSnapshotCache.TryGet(key, out var cached))
            return cached;

        var ocr = await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
        OcrSnapshotCache.Set(key, ocr);
        return ocr;
    }

    private static WhatsAppConversationContext ToContext(ParsedWhatsAppMessages parsed, string raw)
    {
        var cleaned = WhatsAppOcrTextNormalizer.NormalizeMonolithic(raw);
        var visible = parsed.Messages
            .Select(WhatsAppOcrQualityHelper.CleanMessageText)
            .Where(m => !string.IsNullOrWhiteSpace(m) && !WhatsAppOcrQualityHelper.IsTimestampOnly(m))
            .ToList();

        return new WhatsAppConversationContext
        {
            ChatName = parsed.ChatName,
            LatestMessage = visible.LastOrDefault() ?? string.Empty,
            VisibleMessages = visible,
            Timestamps = parsed.Timestamps,
            SenderNames = parsed.Senders,
            Confidence = parsed.Confidence,
            Source = "OCR",
            RawOcrText = cleaned
        };
    }

    private static List<string> BuildVisibleMessages(IReadOnlyList<WhatsAppMessage> parsedMessages, string cleanedLines)
    {
        var fromParsed = parsedMessages
            .Select(m => WhatsAppOcrQualityHelper.CleanMessageText(m.Text))
            .Where(m => !string.IsNullOrWhiteSpace(m) && !WhatsAppOcrQualityHelper.IsTimestampOnly(m))
            .ToList();

        if (fromParsed.Count > 0)
            return fromParsed;

        return cleanedLines
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(WhatsAppOcrQualityHelper.CleanMessageText)
            .Where(m => !string.IsNullOrWhiteSpace(m) && !WhatsAppOcrQualityHelper.IsTimestampOnly(m))
            .ToList();
    }

    internal static WhatsAppConversationContext ParseOcrText(string text, double confidence) =>
        ToContext(WhatsAppMessageParser.Parse(text, confidence), text);

    internal static string ExtractChatName(string headerText) =>
        WhatsAppMessageParser.ExtractChatName(headerText);
}
