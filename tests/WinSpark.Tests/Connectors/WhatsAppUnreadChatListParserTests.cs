using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Tests.Connectors;

public sealed class WhatsAppUnreadChatListParserTests
{
    [Fact]
    public void ParseRelaxedFromText_FindsInlineUnreadRows()
    {
        const string text = """
            Chats
            4
            Pravallika 3
            KTC JOBS 1
            """;

        var summary = WhatsAppUnreadChatListParser.ParseRelaxedFromText(text, 400, 800);

        Assert.True(summary.Chats.Count >= 2);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 3);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("KTC", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 1);
    }

    [Fact]
    public void ParseSearchChatsSectionRows_IgnoresMessagesSectionHits()
    {
        const int width = 400;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("All", 20, 40, 30, 16),
            Line("Groups 2", 60, 40, 70, 16),
            Line("Chats", 20, 80, 50, 16),
            Line("Infosys", 80, 120, 100, 20),
            Line("You: hey", 80, 142, 140, 16),
            Line("Messages", 20, 220, 90, 16),
            Line("Infosys", 80, 260, 100, 20),
            Line("demo msg", 80, 282, 120, 16)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var rows = WhatsAppUnreadChatListParser.ParseSearchChatsSectionRows(ocr, width, height);

        Assert.Contains(rows, r => r.ChatName.Equals("Infosys", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(rows, r => r.ChatName.Contains("demo msg", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, rows.Count(r => r.ChatName.Equals("Infosys", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ParseSearchChatsSectionRows_PrefersRowBelowChatsHeader_NotSearchEcho()
    {
        const int width = 520;
        const int height = 780;
        var lines = new List<RecognizedTextLine>
        {
            Line("All", 20, 40, 30, 16),
            Line("Chats", 20, 80, 50, 16),
            Line("CIVIL-open Elective", 80, 65, 140, 20),
            Line("CIVIL-Open Elective (CSE)", 80, 200, 220, 20),
            Line("Yesterday", 300, 200, 60, 14)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var rows = WhatsAppUnreadChatListParser.ParseSearchChatsSectionRows(ocr, width, height);

        Assert.Single(rows);
        Assert.Equal("CIVIL-Open Elective (CSE)", rows[0].ChatName);
    }

    [Fact]
    public void SearchPanelShowsArchivedMatch_DetectsArchivedLabelBesideChatName()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 80, 50, 16),
            Line("Anusha Gvp", 80, 120, 120, 20),
            Line("Archived", 80, 142, 70, 14),
            Line("Ok", 80, 158, 40, 14)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        Assert.True(WhatsAppUnreadChatListParser.SearchPanelShowsArchivedMatch(ocr, "Anusha Gvp"));
        Assert.False(WhatsAppUnreadChatListParser.SearchPanelShowsArchivedMatch(ocr, "Someone Else"));
    }

    [Fact]
    public void HeaderBandContainsChatName_MatchesLeftAlignedSinglePaneHeader()
    {
        const int width = 520;
        const int height = 780;

        // Single-pane WhatsApp: opened chat header sits near the left edge (x ~ 0.1w),
        // which the two-pane header region (centre >= 0.20w) would miss.
        var lines = new List<RecognizedTextLine>
        {
            Line("CIVIL-Open Elective (CSE)", 52, 28, 220, 22),
            Line("last seen today", 52, 54, 120, 14),
            Line("Type a message", 60, 720, 200, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        Assert.True(WhatsAppUnreadChatListParser.HeaderBandContainsChatName(
            ocr, width, height, "CIVIL-Open Elective (CSE)"));
        Assert.False(WhatsAppUnreadChatListParser.HeaderBandContainsChatName(
            ocr, width, height, "Some Other Group"));
    }

    [Fact]
    public void HeaderBandContainsChatName_IgnoresNameOutsideTopBand()
    {
        const int width = 520;
        const int height = 780;

        // A matching name that appears well below the header band (e.g. still in a
        // chat-list row) must not be treated as an opened-conversation header.
        var lines = new List<RecognizedTextLine>
        {
            Line("Type a message", 60, 720, 200, 20),
            Line("Pravallika", 80, 300, 120, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        Assert.False(WhatsAppUnreadChatListParser.HeaderBandContainsChatName(
            ocr, width, height, "Pravallika"));
    }

    [Fact]
    public void ParseRelaxedFromText_FindsBadgeOnNextLine()
    {
        const string text = """
            Chats
            Pravallika
            3
            """;

        var summary = WhatsAppUnreadChatListParser.ParseRelaxedFromText(text, 400, 800);

        Assert.Single(summary.Chats);
        Assert.Equal(3, summary.Chats[0].UnreadCount);
    }

    [Fact]
    public void ParseRelaxedFromText_RejectsTimeDigitsAsBadge()
    {
        const string text = """
            APSSDC
            12:56
            56
            """;

        var summary = WhatsAppUnreadChatListParser.ParseRelaxedFromText(text, 400, 800);

        Assert.DoesNotContain(summary.Chats, c => c.ChatName.Contains("APSSDC", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 56);
    }

    [Fact]
    public void ParseFullWindow_FindsFourUnreadRows()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("4", 20, 78, 14, 14),
            Line("Meta AI", 80, 150, 120, 20),
            Line("1", 180, 152, 14, 14),
            Line("Pravallika", 80, 220, 140, 20),
            Line("1", 180, 222, 14, 14),
            Line("KTC JOBS", 80, 290, 150, 20),
            Line("4", 180, 292, 16, 16),
            Line("NOVUS CLUB", 80, 360, 170, 20),
            Line("1", 180, 362, 14, 14)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterY = 160, UnreadCount = 1 },
            new() { CenterY = 230, UnreadCount = 1 },
            new() { CenterY = 300, UnreadCount = 4 },
            new() { CenterY = 370, UnreadCount = 1 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 4);

        Assert.Equal(4, summary.Chats.Count);
        Assert.Equal(4, summary.UnreadChatCount);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("KTC", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("NOVUS", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParseFullWindow_WithoutGreenBadges_ParsesMultiLineOcrRows()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("7", 20, 78, 14, 14),
            Line("Pravallika", 80, 100, 140, 20),
            Line("7:38 am", 180, 115, 60, 18),
            Line("Sh nak bayam ve...", 80, 130, 200, 18),
            Line("1", 200, 145, 14, 14),
            Line("KTC JOBS ...", 80, 180, 150, 20),
            Line("7:38 am", 180, 195, 60, 18),
            Line("~kishoreraja691: [", 80, 210, 200, 18),
            Line("5", 200, 225, 14, 14),
            Line("Meta AI", 80, 260, 120, 20),
            Line("7:33 am", 180, 275, 60, 18),
            Line("hii", 80, 290, 80, 18),
            Line("1", 200, 305, 14, 14)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, visualBadges: null, navBadgeHint: 7);

        Assert.Equal(7, summary.UnreadChatCount);
        Assert.True(summary.Chats.Count >= 2);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 1);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("KTC", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 5);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase) && c.UnreadCount == 1);
    }

    [Fact]
    public void ParseUnreadChats_ParsesChatsFromMultiLineOcrOutput()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Pravallika", 80, 100, 140, 20),
            Line("7:38 am", 180, 115, 60, 18),
            Line("Sh nak bayam ve...", 80, 130, 200, 18),
            Line("1", 200, 145, 14, 14),
            Line("KTC JOBS ...", 80, 180, 150, 20),
            Line("7:38 am", 180, 195, 60, 18),
            Line("~kishoreraja691: [", 80, 210, 200, 18),
            Line("5", 200, 225, 14, 14)
        };

        var result = WhatsAppUnreadChatListParser.ParseUnreadChats(lines, expectedTotal: 6, windowWidth: 1000, windowHeight: 800);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, c => c.Name == "Pravallika" && c.Count == 1);
        Assert.Contains(result, c => c.Name.Contains("KTC JOBS", StringComparison.OrdinalIgnoreCase) && c.Count == 5);
    }

    [Fact]
    public void ParseVisibleChatRows_IncludesChatsWithoutUnreadBadge()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Varshith CSE-C", 80, 100, 160, 20),
            Line("6:42 am", 180, 115, 60, 18),
            Line("You: Ok sir", 80, 130, 200, 18),
            Line("Pravallika", 80, 180, 140, 20),
            Line("Yesterday", 180, 195, 80, 18),
            Line("See you", 80, 210, 120, 18)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var result = WhatsAppUnreadChatListParser.ParseVisibleChatRows(ocr, 320, 800);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, c => c.ChatName == "Varshith CSE-C" && c.UnreadCount == 0);
        Assert.Contains(result, c => c.ChatName == "Pravallika" && c.UnreadCount == 0);
    }

    [Fact]
    public void ParseUnreadChats_SkipsChatsWithNoUnreadBadge()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Novus Tec...", 80, 100, 140, 20),
            Line("6:42 am", 180, 115, 60, 18),
            Line("You: Ok sir", 80, 130, 200, 18)
        };

        var result = WhatsAppUnreadChatListParser.ParseUnreadChats(lines, expectedTotal: 0);

        Assert.Empty(result);
    }

    [Fact]
    public void ParseUnreadChats_HandlesTimestampVariants()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Infosys", 80, 100, 120, 20),
            Line("Yesterday", 180, 115, 80, 18),
            Line("You reacted", 80, 130, 120, 18),
            Line("2", 200, 145, 14, 14)
        };

        var result = WhatsAppUnreadChatListParser.ParseUnreadChats(lines, expectedTotal: 2);

        Assert.Single(result);
        Assert.Equal("Infosys", result[0].Name);
        Assert.Equal(2, result[0].Count);
    }

    [Fact]
    public void ParseUnreadChats_SingleDigitAloneIsCount()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("Pravallika", 80, 100, 140, 20),
            Line("1", 200, 130, 14, 14)
        };

        var result = WhatsAppUnreadChatListParser.ParseUnreadChats(lines, expectedTotal: 1);

        Assert.Single(result);
        Assert.Equal(1, result[0].Count);
    }

    [Fact]
    public void ParseUnreadChats_NameIsNeverATimestamp()
    {
        var lines = new List<RecognizedTextLine>
        {
            Line("7:38 am", 180, 100, 60, 18),
            Line("Pravallika", 80, 115, 140, 20),
            Line("preview text", 80, 130, 200, 18),
            Line("3", 200, 145, 14, 14)
        };

        var result = WhatsAppUnreadChatListParser.ParseUnreadChats(lines, expectedTotal: 3);

        Assert.Single(result);
        Assert.Equal("Pravallika", result[0].Name);
        Assert.DoesNotContain(result, c => c.Name.Contains("7:38", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseFullWindow_RejectsTimeHourAsUnreadBadge()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("4", 20, 78, 14, 14),
            Line("Infosys", 80, 500, 120, 20),
            Line("11:26", 150, 498, 60, 18),
            Line("11", 180, 500, 16, 16),
            Line("Nithin", 80, 560, 120, 20),
            Line("13:11", 150, 558, 60, 18),
            Line("11", 180, 560, 16, 16)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height);

        Assert.DoesNotContain(summary.Chats, c => c.ChatName.Contains("Infosys", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(summary.Chats, c => c.ChatName.Contains("Nithin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsLikelyChatName_RejectsMessagePreviewNoise()
    {
        Assert.False(WhatsAppUnreadChatListParser.IsLikelyChatName("General"));
        Assert.False(WhatsAppUnreadChatListParser.IsLikelyChatName("Photo"));
    }

    [Fact]
    public void ParseFullWindow_UnreadChatCountMatchesNamedChatsNotInflated()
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
            new() { CenterY = 228, UnreadCount = 2 },
            new() { CenterY = 298, UnreadCount = 1 },
            new() { CenterY = 368, UnreadCount = 4 },
            new() { CenterY = 438, UnreadCount = 1 },
            new() { CenterY = 508, UnreadCount = 1 },
            new() { CenterY = 578, UnreadCount = 1 },
            new() { CenterY = 648, UnreadCount = 1 },
            new() { CenterY = 718, UnreadCount = 1 },
            new() { CenterY = 788, UnreadCount = 1 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 4);

        Assert.Equal(4, summary.UnreadChatCount);
        Assert.Equal(4, summary.Chats.Count);
        Assert.Equal(8, summary.TotalUnreadMessages);
    }

    [Fact]
    public void ParseFullWindow_DoesNotInventUnreadRowFromOpenHeaderWhenSidebarEmpty()
    {
        const int width = 1200;
        const int height = 900;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("1", 20, 78, 14, 14),
            Line("Meta AI", 450, 28, 220, 24),
            Line("Haha the struggle is real", 520, 420, 320, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, visualBadges: null, navBadgeHint: 1);

        Assert.Empty(summary.Chats);
        Assert.Equal(1, summary.UnreadChatCount);
    }

    [Fact]
    public void TryBuildOpenChatFallbackRow_UsesWindowTitleWhenProvided()
    {
        var row = WhatsAppUnreadChatListParser.TryBuildOpenChatFallbackRow([], 1000, 800, 1, "Pravallika");

        Assert.NotNull(row);
        Assert.Equal("Pravallika", row!.ChatName);
        Assert.Equal(1, row.UnreadCount);
    }

    [Fact]
    public void CleanChatName_RemovesTrailingTime()
    {
        var cleaned = WhatsAppUnreadChatListParser.CleanChatName("APSSDC 12:56");
        Assert.Equal("APSSDC", cleaned);
    }

    [Fact]
    public void ParseFullWindow_FindsChatNameInWiderSidebarColumn()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("1", 20, 78, 14, 14),
            Line("Pravallika", 200, 220, 140, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterY = 230, UnreadCount = 1 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 1);

        Assert.Single(summary.Chats);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParseFullWindow_GreenBadgeWithoutOcrDigitStillProducesNamedRow()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("1", 20, 78, 14, 14),
            Line("KTC JOBS", 80, 220, 150, 20)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterY = 230, UnreadCount = 1 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 1);

        Assert.Single(summary.Chats);
        Assert.Equal("KTC JOBS", summary.Chats[0].ChatName);
        Assert.Equal(1, summary.Chats[0].UnreadCount);
    }

    [Fact]
    public void ParseFullWindow_ExcludesOpenConversation()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("2", 20, 78, 14, 14),
            Line("Meta AI", 80, 218, 120, 20),
            Line("1", 200, 220, 14, 14),
            Line("Pravallika", 80, 288, 140, 20),
            Line("3", 200, 290, 14, 14)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterX = 200, CenterY = 228, UnreadCount = 1 },
            new() { CenterX = 200, CenterY = 298, UnreadCount = 3 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(
            ocr, width, height, badges, navBadgeHint: 2, openChatName: "Meta AI");

        Assert.Single(summary.Chats);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(summary.Chats, c => c.ChatName.Contains("Meta AI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FindRowBadgeNearY_ReadsDigitBesideChatRow()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Pravallika", 80, 218, 140, 20),
            Line("4", 200, 220, 14, 14)
        };

        var count = WhatsAppUnreadChatListParser.FindRowBadgeNearY(lines, width, height, centerY: 228);
        Assert.Equal(4, count);
    }

    [Fact]
    public void ParseFullWindow_WithFourBadgesAndLowNavHint_ReturnsAllVisibleChats()
    {
        const int width = 1000;
        const int height = 800;
        var lines = new List<RecognizedTextLine>
        {
            Line("Chats", 20, 90, 40, 18),
            Line("7", 20, 78, 14, 14),
            Line("Pravallika", 80, 218, 140, 20),
            Line("Mosquitoo", 80, 288, 140, 20),
            Line("Smart India", 80, 358, 150, 20),
            Line("Discussions", 80, 378, 120, 18),
            Line("APSSDC AW", 80, 428, 150, 20),
            Line("General", 80, 448, 100, 18)
        };

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = string.Join('\n', lines.Select(l => l.Text)),
            Lines = lines
        };

        var badges = new List<WhatsAppGreenBadgeHit>
        {
            new() { CenterX = 200, CenterY = 228, UnreadCount = 4 },
            new() { CenterX = 200, CenterY = 298, UnreadCount = 4 },
            new() { CenterX = 200, CenterY = 368, UnreadCount = 1 },
            new() { CenterX = 200, CenterY = 438, UnreadCount = 6 }
        };

        var summary = WhatsAppUnreadChatListParser.ParseFullWindow(ocr, width, height, badges, navBadgeHint: 1);

        Assert.Equal(4, summary.Chats.Count);
        Assert.True(summary.UnreadChatCount >= 4);
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Pravallika", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Mosquitoo", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("Smart India", StringComparison.OrdinalIgnoreCase) ||
                                              c.ChatName.Contains("Discussions", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summary.Chats, c => c.ChatName.Contains("APSSDC", StringComparison.OrdinalIgnoreCase) ||
                                              c.ChatName.Contains("General", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExtractUnreadCount_ParsesParentheticalWhatsAppTitle()
    {
        Assert.Equal(4, CommunicationWindowParser.ExtractUnreadCount("(4) WhatsApp"));
        Assert.Equal(4, CommunicationWindowParser.ExtractUnreadCount("Msedgewebview2 - (4) WhatsApp"));
        Assert.Equal(5, CommunicationWindowParser.ExtractUnreadCount("(5 unread) WhatsApp"));
    }

    private static RecognizedTextLine Line(string text, int x, int y, int width, int height) =>
        new()
        {
            Text = text,
            Confidence = 80,
            BoundingBox = new TextBoundingBox { X = x, Y = y, Width = width, Height = height }
        };
}
