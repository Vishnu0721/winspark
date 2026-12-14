using System.Text.RegularExpressions;
using Serilog;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Parses WhatsApp sidebar OCR (nav badge + chat list rows) into unread chat names and counts.
/// </summary>
internal static class WhatsAppUnreadChatListParser
{
    private const int ChatRowHeightPx = 72;
    private const double NavSplitRatio = 0.18;

    private static readonly Regex BadgeRegex = new(@"^\d{1,3}$", RegexOptions.CultureInvariant);
    private static readonly Regex InlineBadgeRegex = new(@"^(?<name>.+?)\s*(?:\(|\[)?(?<count>\d{1,3})(?:\)|\])?\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex TrailingBadgeRegex = new(@"^(?<name>.+?)\s+(?<count>\d{1,2})$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> TimestampWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Yesterday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday",
        "Today", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"
    };

    private static readonly Regex TimeOfDayRegex = new(
        @"^\d{1,2}:\d{2}\s*(am|pm)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex DateRegex = new(
        @"^\d{1,2}[-/]\d{1,2}[-/]\d{2,4}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex TimeRegex = new(
        @"^(\d{1,2}:\d{2}(\s?[AP]M)?|Yesterday|Today|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday|\d{1,2}/\d{1,2}/\d{2,4})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EmbeddedTimeRegex = new(@"\d{1,2}:\d{2}", RegexOptions.CultureInvariant);
    private static readonly Regex TrailingTimeSuffixRegex = new(@"\s+\d{1,2}:\d{2}(\s?[AP]M)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> SidebarNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "WhatsApp", "Search", "Chats", "Updates", "Channels", "Communities", "Calls", "Settings",
        "Archived", "Starred", "All", "Unread", "Groups", "Favourites", "Favorites",
        "Search or start new chat", "Get WhatsApp for Windows"
    };

    private static readonly HashSet<string> MessagePreviewNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "General", "Photo", "Video", "Audio", "Document", "Sticker", "GIF", "Missed", "Ledu",
        "You", "Reply", "Forwarded", "Deleted", "Poll", "Contact", "Location", "Link", "Voice",
        "message", "typing", "online", "last seen"
    };

    /// <summary>
    /// Parses unread rows from a full-window OCR pass. Line bounding boxes must be in window coordinates.
    /// </summary>
    public static WhatsAppUnreadChatSummary ParseFullWindow(OcrExtractionResult ocr, int windowWidth, int windowHeight) =>
        ParseFullWindow(ocr, windowWidth, windowHeight, visualBadges: null);

    /// <summary>
    /// Parses unread rows using OCR plus optional green-badge pixel hits from a color capture.
    /// </summary>
    public static WhatsAppUnreadChatSummary ParseFullWindow(
        OcrExtractionResult ocr,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<WhatsAppGreenBadgeHit>? visualBadges,
        int navBadgeHint = 0,
        string? openChatName = null)
    {
        if (!HasRecognizedContent(ocr) || windowWidth <= 0 || windowHeight <= 0)
            return WhatsAppUnreadChatSummary.Empty;

        var navBadge = ResolveNavBadgeCount(ocr.Lines, windowWidth, windowHeight, navBadgeHint);
        navBadge = Math.Max(navBadge, navBadgeHint);

        var chatListLines = FilterChatListLines(ocr.Lines, windowWidth, windowHeight);
        var ocrParsed = ParseUnreadChats(chatListLines, navBadge, windowWidth, windowHeight);
        List<WhatsAppParsedChatRow> chats = ocrParsed
            .Select(c => new WhatsAppParsedChatRow
            {
                ChatName = c.Name,
                UnreadCount = c.Count,
                ClickRegionX = c.ClickRegionX,
                ClickRegionY = c.ClickRegionY
            })
            .ToList();

        var detectedBadgeCount = visualBadges?.Count ?? 0;
        if (visualBadges is { Count: > 0 })
        {
            var linesForBadges = ResolveLinesForBadgeMatching(ocr.Lines, chatListLines, windowWidth, windowHeight);
            var badgeList = visualBadges.OrderBy(b => b.CenterY).ToList();
            var badgeRows = ParseVisualBadgeRows(linesForBadges, windowWidth, windowHeight, badgeList, chatListLines);

            chats = MergeStructuredRows(chats, badgeRows);

            if (chats.Count < badgeList.Count)
            {
                var filled = FillMissingBadgeRows(badgeList, chatListLines, windowWidth, windowHeight, chats);
                chats = MergeStructuredRows(chats, filled);
            }
        }

        chats = ExcludeOpenChatRows(chats, openChatName);
        chats = FinalizeUnreadChats(chats, navBadge, capToNavBadge: false);

        var visibleNamed = chats.Count;
        var unreadChatCount = navBadge > 0
            ? Math.Max(navBadge, visibleNamed)
            : visibleNamed > 0 ? visibleNamed : detectedBadgeCount;

        return new WhatsAppUnreadChatSummary
        {
            UnreadChatCount = unreadChatCount,
            TotalUnreadMessages = chats.Count > 0 ? chats.Sum(c => c.UnreadCount) : navBadge,
            Chats = chats,
            Confidence = chats.Count > 0
                ? (visualBadges is { Count: > 0 } ? 90 : 0)
                : navBadge > 0 ? 55 : 0
        };
    }

    private static List<WhatsAppParsedChatRow> MergeStructuredRows(
        IReadOnlyList<WhatsAppParsedChatRow> primary,
        IReadOnlyList<WhatsAppParsedChatRow> secondary)
    {
        if (primary.Count == 0)
            return secondary.ToList();
        if (secondary.Count == 0)
            return primary.ToList();

        var merged = primary.ToList();
        foreach (var row in secondary)
        {
            if (merged.Any(existing => NamesMatch(existing.ChatName, row.ChatName)))
                continue;
            merged.Add(row);
        }

        return merged;
    }

    private static List<WhatsAppParsedChatRow> AlignOcrRowsToGreenBadges(
        IReadOnlyList<WhatsAppParsedChatRow> ocrRows,
        IReadOnlyList<WhatsAppGreenBadgeHit> visualBadges,
        int windowHeight)
    {
        if (ocrRows.Count == 0 || visualBadges.Count == 0)
            return [];

        var rowThreshold = Math.Max(14, windowHeight / 70);
        var aligned = new List<WhatsAppParsedChatRow>();

        foreach (var badge in visualBadges.OrderBy(b => b.CenterY))
        {
            var match = ocrRows
                .Select(row => new
                {
                    Row = row,
                    Distance = Math.Abs(row.ClickRegionY - badge.CenterY)
                })
                .Where(x => x.Distance <= rowThreshold * 2)
                .OrderBy(x => x.Distance)
                .FirstOrDefault();

            if (match is null)
                continue;

            var unreadCount = badge.UnreadCount > 0
                ? badge.UnreadCount
                : match.Row.UnreadCount > 0 ? match.Row.UnreadCount : 1;

            aligned.Add(NormalizeChatRow(new WhatsAppParsedChatRow
            {
                ChatName = match.Row.ChatName,
                UnreadCount = unreadCount,
                ClickRegionX = match.Row.ClickRegionX,
                ClickRegionY = badge.CenterY
            }));
        }

        return DeduplicateRows(aligned.Where(c => IsLikelyChatName(c.ChatName)).ToList());
    }

    private static List<WhatsAppParsedChatRow> FillMissingBadgeRows(
        IReadOnlyList<WhatsAppGreenBadgeHit> visualBadges,
        IReadOnlyList<RecognizedTextLine> chatListLines,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<WhatsAppParsedChatRow> existing)
    {
        if (visualBadges.Count == 0 || chatListLines.Count == 0)
            return [];

        var rowThreshold = Math.Max(12, windowHeight / 80);
        var filled = new List<WhatsAppParsedChatRow>();

        foreach (var badge in visualBadges.OrderBy(b => b.CenterY))
        {
            if (badge.UnreadCount <= 0)
                continue;

            if (existing.Any(row =>
                    Math.Abs(row.ClickRegionY - badge.CenterY) <= rowThreshold * 2 &&
                    IsLikelyChatName(row.ChatName)))
            {
                continue;
            }

            var chatName = FindChatNameNearY(chatListLines, windowWidth, badge.CenterY, rowThreshold);
            if (string.IsNullOrWhiteSpace(chatName))
                continue;

            var (nameLeft, nameRight) = GetNameBounds(windowWidth, navSplitRatio: 0.0, fullWindowLayout: true);
            var clickX = (int)(nameLeft + (nameRight - nameLeft) / 2.0);

            filled.Add(NormalizeChatRow(new WhatsAppParsedChatRow
            {
                ChatName = chatName,
                UnreadCount = badge.UnreadCount > 0 ? badge.UnreadCount : 1,
                ClickRegionX = clickX,
                ClickRegionY = badge.CenterY
            }));
        }

        return DeduplicateRows(filled.Where(c => IsLikelyChatName(c.ChatName)).ToList());
    }

    private static List<WhatsAppParsedChatRow> ParseVisualBadgeRows(
        IReadOnlyList<RecognizedTextLine> chatListLines,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<WhatsAppGreenBadgeHit> visualBadges,
        IReadOnlyList<RecognizedTextLine>? allChatListLines = null)
    {
        var rowThreshold = Math.Max(12, windowHeight / 80);
        var clusters = ClusterLines(chatListLines, rowThreshold);
        var rows = new List<WhatsAppParsedChatRow>();
        var usedClusterIndexes = new HashSet<int>();

        foreach (var badge in visualBadges.OrderBy(b => b.CenterY))
        {
            if (badge.UnreadCount <= 0)
                badge.UnreadCount = 1;

            var chatName = allChatListLines is { Count: > 0 }
                ? FindChatNameNearY(allChatListLines, windowWidth, badge.CenterY, rowThreshold)
                : string.Empty;

            var best = clusters
                .Select((cluster, index) => new
                {
                    Cluster = cluster,
                    Index = index,
                    Distance = Math.Abs(cluster.Average(l => l.BoundingBox.Y + l.BoundingBox.Height / 2.0) - badge.CenterY)
                })
                .Where(x => !usedClusterIndexes.Contains(x.Index))
                .OrderBy(x => x.Distance)
                .FirstOrDefault();

            List<RecognizedTextLine>? matchedCluster = null;
            if (best is not null && best.Cluster.Count > 0 && best.Distance <= rowThreshold * 3)
            {
                usedClusterIndexes.Add(best.Index);
                matchedCluster = best.Cluster;
                if (string.IsNullOrWhiteSpace(chatName))
                    chatName = FindChatName(best.Cluster, windowWidth, navSplitRatio: 0.0, fullWindowLayout: true);
            }

            if (string.IsNullOrWhiteSpace(chatName))
                continue;

            var ocrBadge = matchedCluster is not null
                ? FindRowBadge(matchedCluster, windowWidth, navSplitRatio: 0.0, fullWindowLayout: true)
                : 0;
            var unreadCount = badge.UnreadCount > 0 ? badge.UnreadCount : ocrBadge > 0 ? ocrBadge : 1;

            var (nameLeft, nameRight) = GetNameBounds(windowWidth, navSplitRatio: 0.0, fullWindowLayout: true);
            var clickX = matchedCluster is not null
                ? ComputeClickX(matchedCluster, windowWidth, navSplitRatio: 0.0, fullWindowLayout: true)
                : (int)(nameLeft + (nameRight - nameLeft) / 2.0);

            rows.Add(NormalizeChatRow(new WhatsAppParsedChatRow
            {
                ChatName = chatName,
                UnreadCount = unreadCount,
                ClickRegionX = clickX,
                ClickRegionY = badge.CenterY
            }));
        }

        return DeduplicateRows(rows.Where(c => IsLikelyChatName(c.ChatName)).ToList());
    }

    private static List<WhatsAppParsedChatRow> ExcludeOpenChatRows(
        IReadOnlyList<WhatsAppParsedChatRow> chats,
        string? openChatName)
    {
        if (string.IsNullOrWhiteSpace(openChatName) ||
            openChatName.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
            chats.Count == 0)
        {
            return chats.ToList();
        }

        return chats
            .Where(c => !NamesMatch(c.ChatName, openChatName))
            .ToList();
    }

    internal static int FindRowBadgeNearY(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight,
        double centerY)
    {
        var rowThreshold = Math.Max(12, windowHeight / 80);
        var badgeMinX = windowWidth * 0.14;
        var best = 0;

        foreach (var line in lines)
        {
            var lineCenterY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (Math.Abs(lineCenterY - centerY) > rowThreshold * 2)
                continue;

            var text = line.Text.Trim();
            if (TryParseInlineUnreadLine(text, out _, out var inlineCount))
            {
                if (inlineCount > best)
                    best = inlineCount;
                continue;
            }

            if (!BadgeRegex.IsMatch(text) || !int.TryParse(text, out var n) || n is <= 0 or > 99)
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
            if (centerX < badgeMinX)
                continue;

            if (IsTimeFragmentBadge(n, text))
                continue;

            if (n > best)
                best = n;
        }

        return best;
    }

    private static List<WhatsAppParsedChatRow> FinalizeUnreadChats(
        List<WhatsAppParsedChatRow> chats,
        int navBadge,
        bool capToNavBadge = true)
    {
        chats = DeduplicateRows(chats.Select(NormalizeChatRow).Where(c => IsLikelyChatName(c.ChatName)).ToList());
        chats = chats
            .OrderBy(c => c.ClickRegionY)
            .ThenBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (navBadge <= 0)
            return chats;

        if (LooksLikeTimeFragmentFalsePositive(chats, navBadge))
            return [];

        if (capToNavBadge && chats.Count > navBadge)
            chats = chats.Take(navBadge).ToList();

        return chats;
    }

    private static bool LooksLikeTimeFragmentFalsePositive(IReadOnlyList<WhatsAppParsedChatRow> chats, int navBadge)
    {
        if (chats.Count == 0 || chats.Count >= navBadge)
            return false;

        var distinctCounts = chats.Select(c => c.UnreadCount).Distinct().Count();
        return distinctCounts == 1 && chats[0].UnreadCount is >= 10 and <= 23;
    }

    public static WhatsAppUnreadChatSummary ParseRelaxedFromText(string? rawText, int regionWidth, int regionHeight)
    {
        if (string.IsNullOrWhiteSpace(rawText) || regionWidth <= 0 || regionHeight <= 0)
            return WhatsAppUnreadChatSummary.Empty;

        var lines = rawText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (lines.Count == 0)
            return WhatsAppUnreadChatSummary.Empty;

        var chats = new List<WhatsAppParsedChatRow>();
        var navBadge = 0;
        var rowHeight = Math.Max(24, regionHeight / 20);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            if (line.Contains("Chats", StringComparison.OrdinalIgnoreCase))
            {
                navBadge = Math.Max(navBadge, ExtractStandaloneBadge(line));
                if (navBadge == 0 && i + 1 < lines.Count)
                    navBadge = Math.Max(navBadge, ExtractStandaloneBadge(lines[i + 1]));
            }

            if (TryParseInlineUnreadLine(line, out var inlineName, out var inlineCount) &&
                IsLikelyChatName(inlineName))
            {
                chats.Add(new WhatsAppParsedChatRow
                {
                    ChatName = inlineName,
                    UnreadCount = inlineCount,
                    ClickRegionX = (int)(regionWidth * 0.35),
                    ClickRegionY = Math.Min(regionHeight - rowHeight, i * rowHeight)
                });
                continue;
            }

            var standaloneBadge = ExtractStandaloneBadge(line);
            if (standaloneBadge > 0 &&
                i > 0 &&
                TryResolveBadgeChatName(lines, i, out var badgeChatName) &&
                IsPlausibleUnreadBadge(standaloneBadge, badgeChatName, lines, i))
            {
                chats.Add(new WhatsAppParsedChatRow
                {
                    ChatName = badgeChatName,
                    UnreadCount = standaloneBadge,
                    ClickRegionX = (int)(regionWidth * 0.35),
                    ClickRegionY = Math.Min(regionHeight - rowHeight, (i - 1) * rowHeight)
                });
            }
        }

        chats = DeduplicateRows(chats.Select(NormalizeChatRow).Where(c => IsLikelyChatName(c.ChatName)).ToList());
        var unreadChatCount = Math.Max(navBadge, chats.Count);

        return new WhatsAppUnreadChatSummary
        {
            UnreadChatCount = unreadChatCount,
            TotalUnreadMessages = chats.Count > 0 ? chats.Sum(c => c.UnreadCount) : navBadge,
            Chats = chats,
            Confidence = chats.Count > 0 ? 55 : navBadge > 0 ? 45 : 0
        };
    }

    private static bool TryParseInlineUnreadLine(string line, out string chatName, out int unreadCount)
    {
        chatName = string.Empty;
        unreadCount = 0;

        foreach (var regex in new[] { TrailingBadgeRegex, InlineBadgeRegex })
        {
            var match = regex.Match(line);
            if (!match.Success)
                continue;

            chatName = match.Groups["name"].Value.Trim();
            if (!int.TryParse(match.Groups["count"].Value, out unreadCount) || unreadCount is <= 0 or > 99)
                continue;

            if (!IsLikelyChatName(chatName) || ContainsEmbeddedTime(chatName))
                continue;

            if (!IsPlausibleUnreadBadge(unreadCount, chatName, null, -1))
                continue;

            return true;
        }

        return false;
    }

    private static bool TryResolveBadgeChatName(IReadOnlyList<string> lines, int badgeIndex, out string chatName)
    {
        chatName = string.Empty;
        for (var offset = 1; offset <= 3 && badgeIndex - offset >= 0; offset++)
        {
            var candidate = CleanChatName(lines[badgeIndex - offset]);
            if (!IsLikelyChatName(candidate))
                continue;

            if (TimeRegex.IsMatch(lines[badgeIndex - offset]))
                continue;

            chatName = candidate;
            return true;
        }

        return false;
    }

    private static bool IsPlausibleUnreadBadge(int badge, string chatName, IReadOnlyList<string>? lines, int badgeIndex)
    {
        if (badge is <= 0 or > 99)
            return false;

        if (ContainsEmbeddedTime(chatName))
            return false;

        if (lines is not null && badgeIndex >= 0)
        {
            for (var i = Math.Max(0, badgeIndex - 3); i <= Math.Min(lines.Count - 1, badgeIndex); i++)
            {
                if (IsTimeFragmentBadge(badge, lines[i]))
                    return false;
            }
        }

        return true;
    }

    private static bool IsTimeFragmentBadge(int badge, string line)
    {
        if (!EmbeddedTimeRegex.IsMatch(line))
            return false;

        var match = EmbeddedTimeRegex.Match(line);
        var token = match.Value;
        var parts = token.Split(':');
        if (parts.Length >= 1 && int.TryParse(parts[0], out var hour) && hour == badge)
            return true;
        if (parts.Length >= 2 && int.TryParse(parts[1], out var minute) && minute == badge)
            return true;

        return false;
    }

    private static bool IsTimeFragmentBadge(int badge, IReadOnlyList<RecognizedTextLine> cluster)
    {
        foreach (var line in cluster)
        {
            if (IsTimeFragmentBadge(badge, line.Text))
                return true;
        }

        return false;
    }

    private static WhatsAppParsedChatRow NormalizeChatRow(WhatsAppParsedChatRow row) =>
        new()
        {
            ChatName = CleanChatName(row.ChatName),
            UnreadCount = row.UnreadCount,
            ClickRegionX = row.ClickRegionX,
            ClickRegionY = row.ClickRegionY
        };

    internal static string CleanChatName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var cleaned = TrailingTimeSuffixRegex.Replace(text.Trim(), string.Empty).Trim();
        cleaned = WhatsAppChatNameRules.StripDecorations(cleaned.TrimEnd(':', '.', '-', ' '));
        return cleaned.TrimEnd(':', '.', '-', ' ');
    }

    private static bool ContainsEmbeddedTime(string text) =>
        EmbeddedTimeRegex.IsMatch(text);

    internal static WhatsAppParsedChatRow? TryBuildOpenChatFallbackRow(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight,
        int unreadCount,
        string? windowTitleChatName = null)
    {
        if (unreadCount <= 0)
            return null;

        var chatName = CleanChatName(windowTitleChatName ?? string.Empty);
        if (!IsLikelyChatName(chatName))
            chatName = TryParseConversationHeader(lines, windowWidth, windowHeight) ?? string.Empty;

        if (string.IsNullOrWhiteSpace(chatName))
            return null;

        return new WhatsAppParsedChatRow
        {
            ChatName = chatName,
            UnreadCount = Math.Max(1, unreadCount),
            ClickRegionX = (int)(windowWidth * 0.12),
            ClickRegionY = (int)(windowHeight * 0.12)
        };
    }

    internal static string? ReadConversationHeader(
        OcrExtractionResult ocr,
        int windowWidth,
        int windowHeight)
    {
        if (!HasRecognizedContent(ocr) || windowWidth <= 0 || windowHeight <= 0)
            return null;

        return TryParseConversationHeader(ocr.Lines, windowWidth, windowHeight);
    }

    private static string? TryParseConversationHeader(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight)
    {
        var left = windowWidth * 0.20;
        var right = windowWidth * 0.88;
        var bottom = windowHeight * 0.10;

        var candidate = lines
            .Where(l =>
            {
                var centerX = l.BoundingBox.X + l.BoundingBox.Width / 2.0;
                var centerY = l.BoundingBox.Y + l.BoundingBox.Height / 2.0;
                return centerX >= left && centerX <= right && centerY <= bottom;
            })
            .Where(l => IsLikelyChatName(l.Text) || IsLikelyHeaderName(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ThenByDescending(l => l.Text.Trim().Length)
            .Select(l => CleanChatName(l.Text))
            .FirstOrDefault(name => IsLikelyChatName(name) || IsLikelyHeaderName(name));

        return string.IsNullOrWhiteSpace(candidate) ? null : candidate;
    }

    private static bool IsLikelyHeaderName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 72)
            return false;
        if (SidebarNoise.Contains(trimmed))
            return false;
        if (BadgeRegex.IsMatch(trimmed))
            return false;
        if (TimeRegex.IsMatch(trimmed))
            return false;
        if (trimmed.All(char.IsDigit))
            return false;

        return true;
    }

    private static List<RecognizedTextLine> ResolveLinesForBadgeMatching(
        IReadOnlyList<RecognizedTextLine> allLines,
        IReadOnlyList<RecognizedTextLine> chatListLines,
        int windowWidth,
        int windowHeight)
    {
        if (chatListLines.Count > 0)
            return chatListLines.ToList();

        return FilterSidebarLines(allLines, windowWidth, windowHeight, rightRatio: 0.32);
    }

    private static List<RecognizedTextLine> FilterChatListLines(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight) =>
        FilterSidebarLines(lines, windowWidth, windowHeight, rightRatio: 0.28);

    private static List<RecognizedTextLine> FilterSidebarLines(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight,
        double rightRatio)
    {
        var left = windowWidth * 0.045;
        var right = windowWidth * rightRatio;
        var top = windowHeight * 0.075;

        return lines
            .Where(l =>
            {
                var centerX = l.BoundingBox.X + l.BoundingBox.Width / 2.0;
                var centerY = l.BoundingBox.Y + l.BoundingBox.Height / 2.0;
                return centerX >= left && centerX <= right && centerY >= top;
            })
            .ToList();
    }

    private static bool IsNavStripLine(RecognizedTextLine line, int windowWidth, int windowHeight)
    {
        var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
        var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
        return centerX <= windowWidth * NavSplitRatio && centerY <= windowHeight * 0.22;
    }

    private static int ExtractStandaloneBadge(string line)
    {
        var trimmed = line.Trim();
        if (BadgeRegex.IsMatch(trimmed) && int.TryParse(trimmed, out var n) && n is > 0 and <= 999)
            return n;

        return 0;
    }

    public static WhatsAppUnreadChatSummary MergeSummaries(params WhatsAppUnreadChatSummary[] summaries)
    {
        var chats = summaries
            .SelectMany(s => s.Chats)
            .ToList();

        chats = DeduplicateRows(chats);
        var navBadge = summaries.Max(s => s.UnreadChatCount);
        var unreadChatCount = Math.Max(navBadge, chats.Count);
        if (chats.Count > unreadChatCount)
            unreadChatCount = chats.Count;

        return new WhatsAppUnreadChatSummary
        {
            UnreadChatCount = unreadChatCount,
            TotalUnreadMessages = chats.Count > 0 ? chats.Sum(c => c.UnreadCount) : navBadge,
            Chats = chats,
            Confidence = summaries.Length == 0 ? 0 : summaries.Max(s => s.Confidence)
        };
    }

    public static int ParseNavBadge(OcrExtractionResult ocr, int regionWidth, int regionHeight) =>
        HasRecognizedContent(ocr)
            ? FindNavUnreadChatCount(ocr.Lines, regionWidth, regionHeight)
            : 0;

    public static WhatsAppUnreadChatSummary ParseChatList(OcrExtractionResult ocr, int regionWidth, int regionHeight)
    {
        if (!HasRecognizedContent(ocr) || regionWidth <= 0 || regionHeight <= 0)
            return WhatsAppUnreadChatSummary.Empty;

        var chats = ParseChatRows(ocr.Lines, regionWidth, regionHeight, navSplitRatio: 0.0, unreadOnly: true);
        return new WhatsAppUnreadChatSummary
        {
            UnreadChatCount = chats.Count,
            TotalUnreadMessages = chats.Sum(c => c.UnreadCount),
            Chats = chats,
            Confidence = ocr.Confidence
        };
    }

    public static WhatsAppUnreadChatSummary Parse(OcrExtractionResult ocr, int regionWidth, int regionHeight)
    {
        if (!HasRecognizedContent(ocr) || regionWidth <= 0 || regionHeight <= 0)
            return WhatsAppUnreadChatSummary.Empty;

        var chats = ParseChatRows(ocr.Lines, regionWidth, regionHeight, NavSplitRatio, unreadOnly: true);
        var navBadge = FindNavUnreadChatCount(ocr.Lines, regionWidth, regionHeight);
        var unreadChatCount = Math.Max(navBadge, chats.Count);

        return new WhatsAppUnreadChatSummary
        {
            UnreadChatCount = unreadChatCount,
            TotalUnreadMessages = chats.Count > 0 ? chats.Sum(c => c.UnreadCount) : navBadge,
            Chats = chats,
            Confidence = ocr.Confidence
        };
    }

    public static bool HasRecognizedContent(OcrExtractionResult ocr) =>
        ocr.Lines.Count > 0 || !string.IsNullOrWhiteSpace(ocr.Text);

    /// <summary>Maps OCR line boxes from a cropped region into full-window coordinates.</summary>
    public static OcrExtractionResult ShiftOcrToWindowCoordinates(
        OcrExtractionResult ocr,
        int offsetX,
        int offsetY)
    {
        if (!HasRecognizedContent(ocr) || (offsetX == 0 && offsetY == 0))
            return ocr;

        var lines = ocr.Lines
            .Select(l => new RecognizedTextLine
            {
                Text = l.Text,
                Confidence = l.Confidence,
                BoundingBox = new TextBoundingBox
                {
                    X = l.BoundingBox.X + offsetX,
                    Y = l.BoundingBox.Y + offsetY,
                    Width = l.BoundingBox.Width,
                    Height = l.BoundingBox.Height
                }
            })
            .ToList();

        return new OcrExtractionResult
        {
            Success = ocr.Success,
            Text = ocr.Text,
            Confidence = ocr.Confidence,
            Lines = lines,
            BoundingBoxes = ocr.BoundingBoxes
        };
    }

    public static OcrExtractionResult NormalizeOcrResult(OcrExtractionResult ocr)
    {
        if (ocr.Success || !HasRecognizedContent(ocr))
            return ocr;

        return new OcrExtractionResult
        {
            Success = true,
            Text = ocr.Text,
            Confidence = ocr.Confidence,
            Lines = ocr.Lines,
            BoundingBoxes = ocr.BoundingBoxes
        };
    }

    public static IReadOnlyList<WhatsAppParsedChatRow> ParseVisibleChatRows(
        OcrExtractionResult ocr,
        int regionWidth,
        int regionHeight,
        bool fullWindowLayout = false)
    {
        if (!HasRecognizedContent(ocr) || regionWidth <= 0 || regionHeight <= 0)
            return [];

        return ParseChatRows(ocr.Lines, regionWidth, regionHeight, navSplitRatio: 0.0, unreadOnly: false, fullWindowLayout);
    }

    /// <summary>
    /// Parses only the Chats section of WhatsApp search results (rows above the Messages header).
    /// </summary>
    public static IReadOnlyList<WhatsAppParsedChatRow> ParseSearchChatsSectionRows(
        OcrExtractionResult ocr,
        int regionWidth,
        int regionHeight)
    {
        if (!HasRecognizedContent(ocr) || regionWidth <= 0 || regionHeight <= 0)
            return [];

        var lines = ocr.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ToList();

        var messagesHeaderY = lines
            .Where(l => IsSearchMessagesSectionHeader(l.Text))
            .Select(l => l.BoundingBox.Y)
            .DefaultIfEmpty(int.MaxValue)
            .Min();

        // Rows must sit below the "Chats" section label (and filter chips). OCR
        // often echoes the typed query near the top (e.g. Y≈65) which is not a
        // clickable chat row — clicking there leaves search open (composeOpen=false).
        var chatsSectionMinY = lines
            .Where(l => l.Text.Trim().Equals("Chats", StringComparison.OrdinalIgnoreCase))
            .Select(l => l.BoundingBox.Y + l.BoundingBox.Height + 4)
            .DefaultIfEmpty((int)(regionHeight * 0.12))
            .Max();

        var chatsSectionLines = lines
            .Where(l => l.BoundingBox.Y >= chatsSectionMinY)
            .Where(l => l.BoundingBox.Y < messagesHeaderY - 6)
            .Where(l => !IsSearchPanelChromeLine(l.Text))
            .Where(l => !l.Text.TrimStart().StartsWith("q ", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var rows = new List<WhatsAppParsedChatRow>();
        foreach (var line in chatsSectionLines)
        {
            var name = line.Text.Trim();
            if (!IsLikelyChatName(name))
                continue;

            if (IsTimestamp(name) ||
                IsUnreadCount(name) ||
                name.Equals("Archived", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("You:", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(" is also in this group", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rows.Add(new WhatsAppParsedChatRow
            {
                ChatName = CleanChatName(name),
                UnreadCount = 0,
                // Click the horizontal centre of the chat-list column, not the
                // centre of the (possibly very wide) name text. Long names would
                // otherwise push the click past the list column and miss the row.
                ClickRegionX = Math.Max(24, regionWidth / 2),
                ClickRegionY = line.BoundingBox.Y + Math.Max(12, line.BoundingBox.Height / 2)
            });
        }

        return DeduplicateRows(rows);
    }

    /// <summary>
    /// True when search OCR shows a matching chat row labelled Archived (cannot open until unarchived).
    /// </summary>
    public static bool SearchPanelShowsArchivedMatch(OcrExtractionResult ocr, string chatName)
    {
        if (!HasRecognizedContent(ocr) || string.IsNullOrWhiteSpace(chatName))
            return false;

        var lines = ocr.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ToList();

        for (var i = 0; i < lines.Count; i++)
        {
            var name = lines[i].Text.Trim();
            if (!NamesMatch(chatName, name) && !WhatsAppChatNameRules.ChatNamesMatch(chatName, name))
                continue;

            var nameBottom = lines[i].BoundingBox.Y + lines[i].BoundingBox.Height;
            for (var j = i + 1; j < lines.Count && j < i + 4; j++)
            {
                var next = lines[j].Text.Trim();
                if (lines[j].BoundingBox.Y - nameBottom > 36)
                    break;

                if (next.Equals("Archived", StringComparison.OrdinalIgnoreCase) ||
                    next.Contains("archived", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsSearchMessagesSectionHeader(string text) =>
        text.Trim().Equals("Messages", StringComparison.OrdinalIgnoreCase);

    private static bool IsSearchPanelChromeLine(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= 1)
            return true;

        if (trimmed.Equals("Chats", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("All", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Unread", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Favourites", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Favorites", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.StartsWith("Groups", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length <= 24)
        {
            return true;
        }

        return false;
    }

    private static List<WhatsAppParsedChatRow> ParseChatRows(
        IReadOnlyList<RecognizedTextLine> lines,
        int regionWidth,
        int regionHeight,
        double navSplitRatio,
        bool unreadOnly,
        bool fullWindowLayout = false)
    {
        var filtered = navSplitRatio > 0 && !fullWindowLayout
            ? FilterSidebarLines(lines, regionWidth, regionHeight, rightRatio: 0.78)
            : fullWindowLayout
                ? FilterChatListLines(lines, regionWidth, regionHeight)
                : lines.Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToList();

        var parsed = ParseUnreadChats(filtered, expectedTotal: 0, regionWidth, regionHeight, includeReadChats: !unreadOnly);
        var chats = parsed
            .Select(c => new WhatsAppParsedChatRow
            {
                ChatName = c.Name,
                UnreadCount = c.Count,
                ClickRegionX = c.ClickRegionX,
                ClickRegionY = c.ClickRegionY
            })
            .Where(c => !unreadOnly || c.UnreadCount > 0)
            .ToList();

        return DeduplicateRows(chats.Where(c =>
            (unreadOnly ? c.UnreadCount > 0 : true) && IsLikelyChatName(c.ChatName)).ToList());
    }

    /// <summary>
    /// Groups multi-line WhatsApp sidebar OCR into unread chat rows (name + count per row).
    /// </summary>
    internal static List<UnreadChatInfo> ParseUnreadChats(
        IReadOnlyList<RecognizedTextLine> ocrLines,
        int expectedTotal,
        int windowWidth = 0,
        int windowHeight = 0,
        bool includeReadChats = false)
    {
        Log.Debug("[ChatParser] Raw OCR line count: {Total}", ocrLines.Count);
        foreach (var line in ocrLines)
            Log.Debug("[ChatParser] Line Y={Y} Text='{Text}'", line.BoundingBox.Y, line.Text);

        var groups = GroupLinesByChatRow(ocrLines);
        Log.Debug("[ChatParser] Groups found: {Count}", groups.Count);

        var result = new List<UnreadChatInfo>();
        foreach (var group in groups)
        {
            var extracted = ExtractChatFromGroup(group, windowWidth, includeReadChats);
            if (extracted is null)
                continue;

            result.Add(extracted);
            Log.Debug("[ChatParser] Parsed: '{Name}' = {Count} unread", extracted.Name, extracted.Count);
        }

        var parsedTotal = result.Sum(c => c.Count);
        Log.Debug("[ChatParser] Total parsed={Parsed} vs expected={Expected}", parsedTotal, expectedTotal);
        if (expectedTotal > 0 && parsedTotal != expectedTotal)
        {
            Log.Warning(
                "[ChatParser] Parsed unread total {Parsed} does not match nav badge {Expected} — returning partial results",
                parsedTotal,
                expectedTotal);
        }

        return DeduplicateUnreadChats(result);
    }

    private static List<UnreadChatInfo> DeduplicateUnreadChats(IReadOnlyList<UnreadChatInfo> chats) =>
        chats
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(c => c.Count).First())
            .OrderBy(c => c.ClickRegionY)
            .ToList();

    private static List<List<RecognizedTextLine>> GroupLinesByChatRow(IReadOnlyList<RecognizedTextLine> lines)
    {
        var sorted = lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .Where(l => !IsPinOrSymbol(l.Text.Trim()))
            .OrderBy(l => l.BoundingBox.Y)
            .ToList();

        var groups = new List<List<RecognizedTextLine>>();
        List<RecognizedTextLine>? current = null;
        var groupStartY = 0;

        foreach (var line in sorted)
        {
            var y = line.BoundingBox.Y;
            if (current is null || y - groupStartY > ChatRowHeightPx)
            {
                current = [];
                groups.Add(current);
                groupStartY = y;
            }

            current.Add(line);
        }

        return groups;
    }

    private static UnreadChatInfo? ExtractChatFromGroup(
        IReadOnlyList<RecognizedTextLine> group,
        int windowWidth,
        bool includeReadChats = false)
    {
        if (group.Count == 0)
            return null;

        var ordered = group.OrderBy(l => l.BoundingBox.Y).ToList();
        var texts = ordered
            .Select(l => l.Text.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Where(t => !IsPinOrSymbol(t))
            .Where(t => !SidebarNoise.Contains(t))
            .ToList();

        if (texts.Count == 0)
            return null;

        var unreadCount = 0;
        foreach (var text in texts)
        {
            if (!IsUnreadCount(text) || IsTimestamp(text))
                continue;

            if (int.TryParse(text, out var n) && n is > 0 and <= 999 && n > unreadCount)
                unreadCount = n;
        }

        if (!includeReadChats && unreadCount <= 0)
            return null;

        string? chatName = null;
        RecognizedTextLine? nameLine = null;

        foreach (var line in ordered)
        {
            var text = line.Text.Trim();
            if (IsTimestamp(text))
            {
                if (chatName is not null)
                    break;

                continue;
            }

            if (IsUnreadCount(text) && chatName is null)
                continue;

            if (!IsValidParserName(text))
                continue;

            var cleaned = CleanChatName(text);
            if (chatName is null)
            {
                chatName = cleaned;
                nameLine = line;
                continue;
            }

            if (!WhatsAppChatNameRules.PickerLabelsReferToSameChat(chatName, cleaned))
                break;

            chatName = WhatsAppChatNameRules.PreferLongerPickerLabel(chatName, cleaned);
        }

        if (string.IsNullOrWhiteSpace(chatName))
            return null;

        var clickY = (int)Math.Round(ordered.Average(l => l.BoundingBox.Y + l.BoundingBox.Height / 2.0));
        var clickX = nameLine is not null
            ? (int)Math.Round(nameLine.BoundingBox.X + nameLine.BoundingBox.Width / 2.0)
            : windowWidth > 0
                ? (int)(windowWidth * 0.15)
                : 120;

        return new UnreadChatInfo
        {
            Name = chatName,
            Count = unreadCount,
            ClickRegionX = clickX,
            ClickRegionY = clickY
        };
    }

    private static bool IsTimestamp(string text)
    {
        var trimmed = text.Trim();
        if (TimestampWords.Contains(trimmed))
            return true;

        if (TimeOfDayRegex.IsMatch(trimmed))
            return true;

        if (DateRegex.IsMatch(trimmed))
            return true;

        return TimeRegex.IsMatch(trimmed);
    }

    private static bool IsUnreadCount(string text) =>
        BadgeRegex.IsMatch(text.Trim());

    private static bool IsPinOrSymbol(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (trimmed.Length == 1 && !char.IsLetterOrDigit(trimmed[0]))
            return true;

        return trimmed is "📌" or "•" or "·";
    }

    private static bool IsValidParserName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.StartsWith('~'))
            return false;
        if (SidebarNoise.Contains(trimmed))
            return false;
        if (MessagePreviewNoise.Contains(trimmed))
            return false;
        if (IsLikelyMessagePreview(trimmed))
            return false;
        if (IsUnreadCount(trimmed) || IsTimestamp(trimmed))
            return false;
        if (trimmed.Length is < 2 or > 40)
            return false;

        return true;
    }

    private static int ComputeClickX(
        IReadOnlyList<RecognizedTextLine> cluster,
        int regionWidth,
        double navSplitRatio,
        bool fullWindowLayout)
    {
        var (nameLeft, nameRight) = GetNameBounds(regionWidth, navSplitRatio, fullWindowLayout);
        var nameLines = cluster
            .Where(l => IsLineInNameColumn(l, nameLeft, nameRight) && IsLikelyChatName(l.Text))
            .ToList();

        if (nameLines.Count > 0)
            return (int)Math.Round(nameLines.Average(l => l.BoundingBox.X + l.BoundingBox.Width / 2.0));

        return (int)(nameLeft + (nameRight - nameLeft) / 2.0);
    }

    private static (double Left, double Right) GetNameBounds(int regionWidth, double navSplitRatio, bool fullWindowLayout) =>
        fullWindowLayout
            ? (regionWidth * 0.06, regionWidth * 0.28)
            : (regionWidth * navSplitRatio, regionWidth * 0.78);

    private static double GetBadgeMinX(int regionWidth, double navSplitRatio, bool fullWindowLayout) =>
        fullWindowLayout
            ? regionWidth * 0.14
            : regionWidth * Math.Max(navSplitRatio, 0.55);

    private static List<WhatsAppParsedChatRow> DeduplicateRows(List<WhatsAppParsedChatRow> chats) =>
        chats
            .GroupBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WhatsAppParsedChatRow
            {
                ChatName = g.First().ChatName,
                UnreadCount = g.Max(c => c.UnreadCount),
                ClickRegionX = g.First().ClickRegionX,
                ClickRegionY = g.First().ClickRegionY
            })
            .OrderByDescending(c => c.UnreadCount)
            .ThenBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static int ResolveNavBadgeCount(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight,
        int navBadgeHint)
    {
        var navBadge = FindNavUnreadChatCountFromWindow(lines, windowWidth, windowHeight);
        if (navBadge > 0)
            return navBadge;

        return navBadgeHint > 0 ? navBadgeHint : 0;
    }

    private static int FindNavUnreadChatCountFromWindow(
        IReadOnlyList<RecognizedTextLine> lines,
        int windowWidth,
        int windowHeight)
    {
        var navLines = lines.Where(l => IsNavStripLine(l, windowWidth, windowHeight)).ToList();
        if (navLines.Count > 0)
        {
            var fromNav = FindNavUnreadChatCount(navLines, (int)(windowWidth * NavSplitRatio), windowHeight);
            if (fromNav > 0)
                return fromNav;
        }

        var topBand = windowHeight * 0.14;
        var navCandidates = new List<(int Value, int CenterY)>();

        foreach (var line in lines)
        {
            var text = line.Text.Trim();
            if (!BadgeRegex.IsMatch(text) || !int.TryParse(text, out var n) || n is <= 0 or > 999)
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (centerY > topBand || centerX > windowWidth * 0.12)
                continue;

            navCandidates.Add((n, (int)centerY));
        }

        return navCandidates.Count == 0
            ? 0
            : navCandidates.OrderBy(c => c.CenterY).First().Value;
    }

    private static int FindNavUnreadChatCount(
        IReadOnlyList<RecognizedTextLine> lines,
        int regionWidth,
        int regionHeight)
    {
        var rowThreshold = Math.Max(8, regionHeight / 40);
        var clusters = ClusterLines(lines, rowThreshold);

        foreach (var cluster in clusters)
        {
            if (!cluster.Any(l => l.Text.Contains("Chats", StringComparison.OrdinalIgnoreCase)))
                continue;

            var badge = FindBadgeInCluster(cluster, regionWidth, regionHeight, navOnly: true);
            if (badge > 0)
                return badge;
        }

        var narrowNav = regionWidth < 150;
        var topBand = regionHeight * 0.12;
        var navCandidates = new List<(int Value, int CenterY)>();

        foreach (var line in lines)
        {
            var text = line.Text.Trim();
            if (!BadgeRegex.IsMatch(text) || !int.TryParse(text, out var n) || n is <= 0 or > 999)
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2;
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2;

            if (centerY > topBand)
                continue;

            if (narrowNav || centerX <= regionWidth * NavSplitRatio)
                navCandidates.Add((n, centerY));
        }

        return navCandidates.Count == 0
            ? 0
            : navCandidates.OrderBy(c => c.CenterY).First().Value;
    }

    private static int FindBadgeInCluster(
        IReadOnlyList<RecognizedTextLine> cluster,
        int regionWidth,
        int regionHeight,
        bool navOnly)
    {
        var best = 0;
        var bestY = int.MaxValue;

        foreach (var line in cluster)
        {
            var text = line.Text.Trim();
            if (!BadgeRegex.IsMatch(text) || !int.TryParse(text, out var n) || n is <= 0 or > 999)
                continue;

            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2;
            if (navOnly && centerY > regionHeight * 0.15)
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2;
            if (navOnly && centerX > regionWidth * 0.85)
                continue;

            if (centerY < bestY)
            {
                bestY = centerY;
                best = n;
            }
        }

        return best;
    }

    private static int FindRowBadge(
        IReadOnlyList<RecognizedTextLine> cluster,
        int regionWidth,
        double navSplitRatio,
        bool fullWindowLayout = false)
    {
        var badgeMinX = GetBadgeMinX(regionWidth, navSplitRatio, fullWindowLayout);
        var best = 0;
        var bestScore = -1;

        foreach (var line in cluster)
        {
            var text = line.Text.Trim();
            if (TryParseInlineUnreadLine(text, out _, out var inlineCount))
            {
                if (IsTimeFragmentBadge(inlineCount, cluster))
                    continue;

                var inlineScore = line.BoundingBox.X + line.BoundingBox.Width;
                if (inlineScore > bestScore)
                {
                    bestScore = inlineScore;
                    best = inlineCount;
                }
                continue;
            }

            if (!BadgeRegex.IsMatch(text) || !int.TryParse(text, out var n) || n is <= 0 or > 99)
                continue;

            var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
            if (centerX < badgeMinX)
                continue;

            if (IsTimeFragmentBadge(n, cluster))
                continue;

            var score = (line.BoundingBox.X + line.BoundingBox.Width) * 10 + line.BoundingBox.Y;
            if (score > bestScore)
            {
                bestScore = score;
                best = n;
            }
        }

        return best;
    }

    private static string FindChatName(
        IReadOnlyList<RecognizedTextLine> cluster,
        int regionWidth,
        double navSplitRatio,
        bool fullWindowLayout = false)
    {
        var (nameLeft, nameRight) = GetNameBounds(regionWidth, navSplitRatio, fullWindowLayout);
        var clusterTop = cluster.Min(l => l.BoundingBox.Y);
        var titleBandBottom = clusterTop + Math.Max(18, cluster.Max(l => l.BoundingBox.Height));

        var candidates = cluster
            .Where(l => IsLineInNameColumn(l, nameLeft, nameRight))
            .Where(l => l.BoundingBox.Y <= titleBandBottom)
            .Where(l => IsLikelyChatName(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ThenByDescending(l => l.Text.Trim().Length)
            .ThenBy(l => l.BoundingBox.X)
            .Select(l => l.Text.Trim())
            .ToList();

        return candidates.FirstOrDefault() ?? string.Empty;
    }

    private static string FindChatNameNearY(
        IReadOnlyList<RecognizedTextLine> chatListLines,
        int windowWidth,
        double centerY,
        int rowThreshold)
    {
        var (nameLeft, nameRight) = GetNameBounds(windowWidth, navSplitRatio: 0.0, fullWindowLayout: true);

        return chatListLines
            .Where(l => Math.Abs(l.BoundingBox.Y + l.BoundingBox.Height / 2.0 - centerY) <= rowThreshold * 2.5)
            .Where(l => IsLineInNameColumn(l, nameLeft, nameRight))
            .Where(l => IsLikelyChatName(l.Text) || IsLikelyHeaderName(l.Text))
            .OrderBy(l => l.BoundingBox.Y)
            .ThenBy(l => Math.Abs(l.BoundingBox.Y + l.BoundingBox.Height / 2.0 - centerY))
            .ThenByDescending(l => l.Text.Trim().Length)
            .Select(l => CleanChatName(l.Text))
            .FirstOrDefault(name => IsLikelyChatName(name) || IsLikelyHeaderName(name)) ?? string.Empty;
    }

    private static bool IsLineInNameColumn(RecognizedTextLine line, double nameLeft, double nameRight)
    {
        var centerX = line.BoundingBox.X + line.BoundingBox.Width / 2.0;
        var leftEdge = line.BoundingBox.X;
        return (centerX >= nameLeft && centerX <= nameRight) ||
               (leftEdge >= nameLeft && leftEdge <= nameRight);
    }

    internal static bool IsLikelyChatName(string text) => WhatsAppChatNameRules.IsLikelyChatName(text);

    internal static bool IsLikelyMessagePreview(string text) => WhatsAppChatNameRules.IsLikelyMessagePreview(text);

    internal static bool NamesMatch(string requested, string candidate) =>
        WhatsAppChatNameRules.ChatNamesMatch(requested, candidate);

    internal static bool NamesMatchOcrTolerant(string requested, string candidate) =>
        WhatsAppChatNameRules.ChatNamesMatch(requested, candidate) ||
        WhatsAppChatNameRules.OcrLikelyMatches(requested, candidate);

    internal static bool ConversationHeaderMatches(
        OcrExtractionResult ocr,
        int windowWidth,
        int windowHeight,
        string chatName)
    {
        if (!HasRecognizedContent(ocr) || string.IsNullOrWhiteSpace(chatName))
            return false;

        var header = TryParseConversationHeader(ocr.Lines, windowWidth, windowHeight);
        return !string.IsNullOrWhiteSpace(header) && NamesMatchOcrTolerant(chatName, header);
    }

    /// <summary>
    /// Layout-agnostic header check: scans the top band of the window at ANY
    /// horizontal position for the chat name. Unlike <see cref="ConversationHeaderMatches"/>
    /// this does not assume a two-pane layout, so it also recognises the header
    /// when WhatsApp shows a single-pane (list-only / narrow) window where the
    /// opened chat's title sits near the left edge.
    /// </summary>
    internal static bool HeaderBandContainsChatName(
        OcrExtractionResult ocr,
        int windowWidth,
        int windowHeight,
        string chatName)
    {
        if (!HasRecognizedContent(ocr) || string.IsNullOrWhiteSpace(chatName) || windowHeight <= 0)
            return false;

        var bottom = windowHeight * 0.16;

        foreach (var line in ocr.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text))
                continue;

            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2.0;
            if (centerY > bottom)
                continue;

            if (line.Text.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
                continue;

            var name = CleanChatName(line.Text);
            if (!IsLikelyChatName(name) && !IsLikelyHeaderName(name))
                continue;

            if (NamesMatchOcrTolerant(chatName, name))
                return true;
        }

        return false;
    }

    private static List<List<RecognizedTextLine>> ClusterLines(
        IReadOnlyList<RecognizedTextLine> lines,
        int rowThresholdPx)
    {
        var sorted = lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .OrderBy(l => l.BoundingBox.Y + l.BoundingBox.Height / 2)
            .ToList();

        var clusters = new List<List<RecognizedTextLine>>();
        List<RecognizedTextLine>? current = null;
        var currentCenterY = 0;

        foreach (var line in sorted)
        {
            var centerY = line.BoundingBox.Y + line.BoundingBox.Height / 2;
            if (current is null || Math.Abs(centerY - currentCenterY) > rowThresholdPx)
            {
                current = [line];
                clusters.Add(current);
                currentCenterY = centerY;
            }
            else
            {
                current.Add(line);
                currentCenterY = (currentCenterY + centerY) / 2;
            }
        }

        return clusters;
    }
}

internal sealed class UnreadChatInfo
{
    public string Name { get; init; } = string.Empty;
    public int Count { get; init; }
    public int ClickRegionX { get; init; }
    public int ClickRegionY { get; init; }
}

internal sealed class WhatsAppParsedChatRow
{
    public string ChatName { get; init; } = string.Empty;
    public int UnreadCount { get; init; }
    public int ClickRegionX { get; init; }
    public int ClickRegionY { get; init; }
}

internal sealed class WhatsAppUnreadChatSummary
{
    public static WhatsAppUnreadChatSummary Empty { get; } = new();

    public int UnreadChatCount { get; init; }
    public int TotalUnreadMessages { get; init; }
    public IReadOnlyList<WhatsAppParsedChatRow> Chats { get; init; } = [];
    public double Confidence { get; init; }
}
