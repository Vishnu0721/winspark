using System.Diagnostics;
using System.Text;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Vision;
using WinSpark.Domain.Models;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class VisualChatDetector : IVisualChatDetector
{
    private const double GptEscalationThreshold = 60;
    private const double ChatMatchThreshold = 0.7;

    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IVisualIntelligenceService _visualIntelligence;
    private readonly IWindowVisualCaptureService _capture;
    private readonly IOcrService _ocr;
    private readonly IWhatsAppVisualLayoutService _layout;

    public VisualChatDetector(
        IWhatsAppOcrReader ocrReader,
        IVisualIntelligenceService visualIntelligence,
        IWindowVisualCaptureService capture,
        IOcrService ocr,
        IWhatsAppVisualLayoutService layout)
    {
        _ocrReader = ocrReader;
        _visualIntelligence = visualIntelligence;
        _capture = capture;
        _ocr = ocr;
        _layout = layout;
    }

    public async Task<VisualChatDetectionResult> DetectAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        var expectedChat = CommunicationWindowParser.ExtractConversationTitle(window.Title, "- WhatsApp");
        if (string.IsNullOrWhiteSpace(expectedChat))
            expectedChat = WhatsAppOperationTrace.Instance.BeforeFingerprint?.ChatName ?? string.Empty;

        var titleChat = expectedChat;
        if (!string.IsNullOrWhiteSpace(titleChat) && !titleChat.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            return new VisualChatDetectionResult
            {
                Detected = true,
                ChatName = titleChat,
                Confidence = 90,
                Source = "WindowTitle"
            };
        }

        var (headerText, headerConfidence) = await ReadHeaderOcrAsync(window, tight: false, cancellationToken).ConfigureAwait(false);
        Debug.WriteLine($"[VisualChatDetector] Header OCR (full): \"{headerText}\" confidence={headerConfidence:F1}");

        var chatName = ExtractFirstLine(headerText);
        var confidence = headerConfidence;

        if (confidence < 70)
        {
            var (tightText, tightConfidence) = await ReadHeaderOcrAsync(window, tight: true, cancellationToken).ConfigureAwait(false);
            Debug.WriteLine($"[VisualChatDetector] Header OCR (tight 60px): \"{tightText}\" confidence={tightConfidence:F1}");
            if (tightConfidence > confidence || !string.IsNullOrWhiteSpace(ExtractFirstLine(tightText)))
            {
                headerText = tightText;
                chatName = ExtractFirstLine(tightText);
                confidence = tightConfidence;
            }
        }

        if (string.IsNullOrWhiteSpace(chatName))
        {
            var context = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
            chatName = context.ChatName;
            confidence = context.Confidence;
            headerText = context.RawOcrText;
            Debug.WriteLine($"[VisualChatDetector] Fallback conversation OCR: \"{headerText}\" chatName=\"{chatName}\"");
        }

        if (confidence < GptEscalationThreshold)
        {
            var improved = await _visualIntelligence.InterpretLowConfidenceAsync(
                headerText, window.Title, null, confidence, cancellationToken).ConfigureAwait(false);
            if (improved is not null && !string.IsNullOrWhiteSpace(improved.ChatName))
            {
                chatName = improved.ChatName;
                confidence = Math.Max(confidence, improved.Confidence);
            }
        }

        var matchConfidence = ChatNameMatchConfidence(chatName, expectedChat);
        if (!string.IsNullOrWhiteSpace(expectedChat) && matchConfidence >= ChatMatchThreshold)
        {
            Debug.WriteLine($"[VisualChatDetector] Fuzzy chat match: \"{chatName}\" ≈ \"{expectedChat}\" ({matchConfidence:P0})");
            return new VisualChatDetectionResult
            {
                Detected = true,
                ChatName = chatName,
                Confidence = Math.Max(confidence, matchConfidence * 100),
                Source = "OCR+Fuzzy"
            };
        }

        return new VisualChatDetectionResult
        {
            Detected = !string.IsNullOrWhiteSpace(chatName),
            ChatName = chatName,
            Confidence = confidence,
            Source = confidence >= GptEscalationThreshold ? "OCR" : "OCR+GPT"
        };
    }

    private async Task<(string Text, double Confidence)> ReadHeaderOcrAsync(
        WindowInfo window, bool tight, CancellationToken cancellationToken)
    {
        var (w, h) = WindowCaptureNative.GetWindowSize(window.Handle);
        CaptureRegion region;
        if (tight && w > 0 && h > 0)
        {
            var header = _layout.GetRegion(w, h, "ChatHeader");
            region = new CaptureRegion
            {
                X = header.X,
                Y = header.Y,
                Width = header.Width,
                Height = Math.Min(60, header.Height)
            };
        }
        else
        {
            var capture = await _capture.CaptureAreaAsync(window.Handle, WindowCaptureArea.ChatHeader, cancellationToken).ConfigureAwait(false);
            var ocr = await _ocr.ExtractTextAsync(capture.ImageBytes, cancellationToken).ConfigureAwait(false);
            return (ocr.Text, ocr.Confidence);
        }

        var regionCapture = await _capture.CaptureRegionAsync(window.Handle, region, cancellationToken).ConfigureAwait(false);
        var regionOcr = await _ocr.ExtractTextAsync(regionCapture.ImageBytes, cancellationToken).ConfigureAwait(false);
        return (regionOcr.Text, regionOcr.Confidence);
    }

    private static string ExtractFirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.Length > 0 && !l.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
        ?? string.Empty;

    internal static string NormalizeChatName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var c in name.Trim())
        {
            if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c is '-' or '_' or '.')
                sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    internal static double ChatNameMatchConfidence(string extracted, string expected)
    {
        var a = NormalizeChatName(extracted).ToLowerInvariant();
        var b = NormalizeChatName(expected).ToLowerInvariant();
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            return 0;
        if (a == b)
            return 1.0;
        if (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
            return 0.85;

        var aTokens = a.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bTokens = b.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (aTokens.Length == 0 || bTokens.Length == 0)
            return 0;

        var overlap = aTokens.Count(t => bTokens.Any(u => u.Contains(t, StringComparison.Ordinal) || t.Contains(u, StringComparison.Ordinal)));
        return overlap / (double)Math.Max(aTokens.Length, bTokens.Length);
    }
}
