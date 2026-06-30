using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Tests.Connectors;

public sealed class WhatsAppUnreadChatScanComposerTests
{
    [Fact]
    public void Compose_PrefersUiaNameWhenGreenBadgePresent()
    {
        var uiaRows = new List<WhatsAppChatListUiAutomation.UnreadChatRow>
        {
            new("Pravallika", 4, 120, 250, "Okasari kanuko")
        };

        var ocrSummary = new WhatsAppUnreadChatSummary
        {
            Chats =
            [
                new WhatsAppParsedChatRow
                {
                    ChatName = "Wrong Name",
                    UnreadCount = 4,
                    ClickRegionX = 100,
                    ClickRegionY = 230
                }
            ]
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterX = 200, CenterY = 230, UnreadCount = 4 }
        };

        var screenRect = new NativeMethods.RECT { Left = 10, Top = 20, Right = 1010, Bottom = 820 };
        var result = WhatsAppUnreadChatScanComposer.Compose(
            uiaRows,
            ocrSummary,
            badges,
            screenRect,
            windowWidth: 1000,
            windowHeight: 800,
            openChatName: null,
            navBadgeHint: 4,
            focused: true,
            sourcePrefix: "Test",
            rawOcrText: string.Empty,
            diagnosticImagePath: null);

        Assert.Single(result.Chats);
        Assert.Equal("Pravallika", result.Chats[0].ChatName);
        Assert.Equal(4, result.Chats[0].UnreadCount);
        Assert.Contains("UIA", result.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GreenBadge", result.Source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Compose_AlignsUiaMergeRowsWhenBadgeDigitMissing()
    {
        var uiaMergeRows = new List<WhatsAppChatListUiAutomation.UnreadChatRow>
        {
            new("Pravallika", 0, 120, 250, "Okasari kanuko"),
            new("KTC JOBS", 0, 120, 330, "New openings"),
            new("Meta AI", 0, 120, 410, "Hello")
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterX = 200, CenterY = 250, UnreadCount = 1 },
            new() { CenterX = 200, CenterY = 330, UnreadCount = 5 },
            new() { CenterX = 200, CenterY = 410, UnreadCount = 1 }
        };

        var screenRect = new NativeMethods.RECT { Left = 10, Top = 20, Right = 1010, Bottom = 820 };
        var result = WhatsAppUnreadChatScanComposer.Compose(
            [],
            WhatsAppUnreadChatSummary.Empty,
            badges,
            screenRect,
            windowWidth: 1000,
            windowHeight: 800,
            openChatName: null,
            navBadgeHint: 7,
            focused: true,
            sourcePrefix: "Test",
            rawOcrText: string.Empty,
            diagnosticImagePath: null,
            uiaMergeRows);

        Assert.Equal(3, result.Chats.Count);
        Assert.Contains(result.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Chats, c => c.ChatName.Contains("KTC", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Compose_ExcludesOpenConversation()
    {
        var uiaRows = new List<WhatsAppChatListUiAutomation.UnreadChatRow>
        {
            new("Meta AI", 1, 120, 300, "Hello"),
            new("Pravallika", 3, 120, 380, "Hi")
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterX = 200, CenterY = 280, UnreadCount = 1 },
            new() { CenterX = 200, CenterY = 360, UnreadCount = 3 }
        };

        var screenRect = new NativeMethods.RECT { Left = 0, Top = 20, Right = 1000, Bottom = 820 };
        var result = WhatsAppUnreadChatScanComposer.Compose(
            uiaRows,
            WhatsAppUnreadChatSummary.Empty,
            badges,
            screenRect,
            1000,
            800,
            openChatName: "Meta AI",
            navBadgeHint: 2,
            focused: true,
            "Test",
            string.Empty,
            null);

        Assert.Single(result.Chats);
        Assert.Contains(result.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShiftOcrToWindowCoordinates_OffsetsLineBoxes()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Pravallika",
                    BoundingBox = new TextBoundingBox { X = 80, Y = 120, Width = 100, Height = 20 }
                }
            ]
        };

        var shifted = WhatsAppUnreadChatListParser.ShiftOcrToWindowCoordinates(ocr, offsetX: 50, offsetY: 100);
        Assert.Equal(130, shifted.Lines[0].BoundingBox.X);
        Assert.Equal(220, shifted.Lines[0].BoundingBox.Y);
    }
}
