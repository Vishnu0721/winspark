using System.Drawing;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Tests.Connectors;

public sealed class WhatsAppGreenBadgeDetectorTests
{
    private const string DiagnosticCapture =
        @"C:\Users\bv793\AppData\Local\Temp\winspark\sidebar\sidebar_132042_FullWindow_20260614_082729_990.png";

    [Fact]
    public void Detect_FindsMultipleGreenBadgesInRealCapture()
    {
        if (!File.Exists(DiagnosticCapture))
            return;

        var bytes = File.ReadAllBytes(DiagnosticCapture);
        using var bitmap = new Bitmap(new MemoryStream(bytes));
        var scan = WhatsAppGreenBadgeDetector.Scan(bytes, bitmap.Width, bitmap.Height);

        Assert.True(scan.ChatListBadges.Count >= 3, $"Expected at least 3 chat-list badges, found {scan.ChatListBadges.Count}");
        Assert.NotNull(scan.NavBadge);
    }

    [Fact]
    public void ParseFullWindow_UsesVisualBadgesWhenOcrMissesDigits()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("4", 20, 78, 14, 14),
            Line("Pravallika", 80, 218, 140, 20),
            Line("Meta AI", 80, 288, 120, 20),
            Line("KTC JOBS", 80, 358, 150, 20),
            Line("NOVUS CLUB", 80, 428, 170, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterY = 228, UnreadCount = 1 },
            new() { CenterY = 298, UnreadCount = 1 },
            new() { CenterY = 368, UnreadCount = 4 },
            new() { CenterY = 438, UnreadCount = 1 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 4);

        Assert.Equal(4, summary.UnreadChatCount);
        Assert.Equal(4, summary.Chats.Count);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("KTC", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("NOVUS", StringComparison.OrdinalIgnoreCase));
    }

    private static RecognizedTextLine Line(string text, int x, int y, int width, int height) =>
        new()
        {
            Text = text,
            Confidence = 80,
            BoundingBox = new TextBoundingBox { X = x, Y = y, Width = width, Height = height }
        };
}
