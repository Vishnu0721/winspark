using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Merges UIA + left-panel OCR unread rows and validates against green badge hits.
/// </summary>
internal static class WhatsAppUnreadChatScanComposer
{
    private const int YMatchTolerancePx = 35;

    internal static WhatsAppSidebarScanResult Compose(
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> uiaRows,
        WhatsAppUnreadChatSummary ocrSummary,
        IReadOnlyList<WhatsAppGreenBadgeHit> greenBadges,
        NativeMethods.RECT screenRect,
        int windowWidth,
        int windowHeight,
        string? openChatName,
        int navBadgeHint,
        bool focused,
        string sourcePrefix,
        string rawOcrText,
        string? diagnosticImagePath,
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow>? uiaMergeRows = null)
    {
        var nameRows = BuildNameRowLookup(uiaRows, uiaMergeRows);
        var merged = new List<WhatsAppSidebarChatInfo>();

        if (greenBadges.Count > 0)
        {
            foreach (var badge in greenBadges.OrderBy(b => b.CenterY))
            {
                var badgeCount = badge.UnreadCount > 0 ? badge.UnreadCount : 1;
                var badgeScreenY = screenRect.Top + badge.CenterY;
                var uiaMatch = FindUiaRowNearY(nameRows, badgeScreenY, YMatchTolerancePx);
                var ocrMatch = FindOcrRowNearY(ocrSummary.Chats, badge.CenterY, YMatchTolerancePx);

                var chatName = !string.IsNullOrWhiteSpace(uiaMatch?.ChatName)
                    ? uiaMatch!.ChatName
                    : ocrMatch?.ChatName ?? string.Empty;

                if (string.IsNullOrWhiteSpace(chatName) || !WhatsAppUnreadChatListParser.IsLikelyChatName(chatName))
                    continue;

                if (IsOpenChat(chatName, openChatName))
                    continue;

                var unreadCount = badgeCount > 0
                    ? badgeCount
                    : uiaMatch?.UnreadCount ?? ocrMatch?.UnreadCount ?? 1;

                var clickX = uiaMatch?.ClickScreenX ?? (screenRect.Left + (ocrMatch?.ClickRegionX ?? (int)(windowWidth * 0.15)));
                var clickY = uiaMatch?.ClickScreenY ?? (screenRect.Top + badge.CenterY);

                merged.Add(new WhatsAppSidebarChatInfo
                {
                    ChatName = chatName,
                    UnreadCount = unreadCount,
                    ClickScreenX = clickX,
                    ClickScreenY = clickY
                });
            }
        }

        if (merged.Count == 0)
            merged = MergeFromStructuredSources(uiaRows, ocrSummary, openChatName, screenRect);

        if (merged.Count == 0 && nameRows.Count > 0 && greenBadges.Count > 0)
            merged = AlignBadgesToUiaNames(greenBadges, nameRows, openChatName, screenRect, windowWidth);

        if (merged.Count == 0 && ocrSummary.Chats.Count > 0)
            merged = MergeFromStructuredSources([], ocrSummary, openChatName, screenRect);

        merged = Deduplicate(merged);

        var unreadChatCount = navBadgeHint > 0
            ? Math.Max(navBadgeHint, merged.Count)
            : merged.Count > 0 ? merged.Count : ocrSummary.UnreadChatCount;

        if (merged.Count > 0 && unreadChatCount < merged.Count)
            unreadChatCount = merged.Count;

        var source = BuildSource(sourcePrefix, uiaRows.Count, nameRows.Count, ocrSummary.Chats.Count, greenBadges.Count, merged.Count);
        var hasNamedChats = merged.Count > 0;
        var hasSignal = hasNamedChats || unreadChatCount > 0;

        return new WhatsAppSidebarScanResult
        {
            Success = hasSignal,
            UnreadChatCount = unreadChatCount,
            Chats = merged,
            Source = source,
            RawOcrText = rawOcrText,
            FocusVerified = focused,
            DiagnosticImagePath = diagnosticImagePath,
            FailureReason = hasNamedChats
                ? null
                : unreadChatCount > 0
                    ? "Unread count detected — chat names not resolved. Keep WhatsApp chat list visible and Refresh."
                    : "No verified unread chats — keep WhatsApp chat list visible and Refresh."
        };
    }

    private static List<WhatsAppChatListUiAutomation.UnreadChatRow> BuildNameRowLookup(
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> uiaRows,
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow>? uiaMergeRows)
    {
        var lookup = new List<WhatsAppChatListUiAutomation.UnreadChatRow>();
        foreach (var row in (uiaMergeRows ?? uiaRows).Concat(uiaRows))
        {
            if (string.IsNullOrWhiteSpace(row.ChatName))
                continue;
            if (!WhatsAppUnreadChatListParser.IsLikelyChatName(row.ChatName))
                continue;
            if (lookup.Any(existing => WhatsAppUnreadChatListParser.NamesMatch(existing.ChatName, row.ChatName)))
                continue;
            lookup.Add(row);
        }

        return lookup.OrderBy(r => r.ClickScreenY).ToList();
    }

    private static List<WhatsAppSidebarChatInfo> MergeFromStructuredSources(
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> uiaRows,
        WhatsAppUnreadChatSummary ocrSummary,
        string? openChatName,
        NativeMethods.RECT screenRect)
    {
        var merged = new List<WhatsAppSidebarChatInfo>();

        foreach (var row in uiaRows.Where(r => r.UnreadCount > 0))
        {
            if (IsOpenChat(row.ChatName, openChatName))
                continue;
            if (!WhatsAppUnreadChatListParser.IsLikelyChatName(row.ChatName))
                continue;

            merged.Add(new WhatsAppSidebarChatInfo
            {
                ChatName = row.ChatName,
                UnreadCount = row.UnreadCount,
                ClickScreenX = row.ClickScreenX,
                ClickScreenY = row.ClickScreenY
            });
        }

        if (merged.Count > 0)
            return merged;

        foreach (var row in ocrSummary.Chats)
        {
            if (row.UnreadCount <= 0 || !WhatsAppUnreadChatListParser.IsLikelyChatName(row.ChatName))
                continue;
            if (IsOpenChat(row.ChatName, openChatName))
                continue;

            merged.Add(new WhatsAppSidebarChatInfo
            {
                ChatName = row.ChatName,
                UnreadCount = row.UnreadCount,
                ClickScreenX = screenRect.Left + row.ClickRegionX,
                ClickScreenY = screenRect.Top + row.ClickRegionY
            });
        }

        return merged;
    }

    private static List<WhatsAppSidebarChatInfo> AlignBadgesToUiaNames(
        IReadOnlyList<WhatsAppGreenBadgeHit> greenBadges,
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> nameRows,
        string? openChatName,
        NativeMethods.RECT screenRect,
        int windowWidth)
    {
        var merged = new List<WhatsAppSidebarChatInfo>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var badge in greenBadges.OrderBy(b => b.CenterY))
        {
            var badgeScreenY = screenRect.Top + badge.CenterY;
            var uiaMatch = FindUiaRowNearY(nameRows, badgeScreenY, YMatchTolerancePx);
            if (uiaMatch is null || usedNames.Contains(uiaMatch.ChatName))
                continue;
            if (IsOpenChat(uiaMatch.ChatName, openChatName))
                continue;

            usedNames.Add(uiaMatch.ChatName);
            merged.Add(new WhatsAppSidebarChatInfo
            {
                ChatName = uiaMatch.ChatName,
                UnreadCount = badge.UnreadCount > 0 ? badge.UnreadCount : Math.Max(1, uiaMatch.UnreadCount),
                ClickScreenX = uiaMatch.ClickScreenX > 0 ? uiaMatch.ClickScreenX : screenRect.Left + (int)(windowWidth * 0.15),
                ClickScreenY = uiaMatch.ClickScreenY > 0 ? uiaMatch.ClickScreenY : badgeScreenY
            });
        }

        return merged;
    }

    private static WhatsAppChatListUiAutomation.UnreadChatRow? FindUiaRowNearY(
        IReadOnlyList<WhatsAppChatListUiAutomation.UnreadChatRow> rows,
        double centerY,
        int yMatchTolerance)
    {
        return rows
            .Select(r => new { Row = r, Distance = Math.Abs(r.ClickScreenY - centerY) })
            .Where(x => x.Distance <= yMatchTolerance)
            .OrderBy(x => x.Distance)
            .Select(x => x.Row)
            .FirstOrDefault();
    }

    private static WhatsAppParsedChatRow? FindOcrRowNearY(
        IReadOnlyList<WhatsAppParsedChatRow> rows,
        double centerY,
        int yMatchTolerance)
    {
        return rows
            .Select(r => new { Row = r, Distance = Math.Abs(r.ClickRegionY - centerY) })
            .Where(x => x.Distance <= yMatchTolerance)
            .Select(x => x.Row)
            .FirstOrDefault();
    }

    private static bool IsOpenChat(string chatName, string? openChatName)
    {
        if (string.IsNullOrWhiteSpace(openChatName))
            return false;

        return WhatsAppUnreadChatListParser.NamesMatch(chatName, openChatName);
    }

    private static List<WhatsAppSidebarChatInfo> Deduplicate(IReadOnlyList<WhatsAppSidebarChatInfo> chats) =>
        chats
            .GroupBy(c => c.ChatName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WhatsAppSidebarChatInfo
            {
                ChatName = g.First().ChatName,
                UnreadCount = g.Max(c => c.UnreadCount),
                ClickScreenX = g.First().ClickScreenX,
                ClickScreenY = g.First().ClickScreenY
            })
            .OrderBy(c => c.ClickScreenY)
            .ToList();

    private static string BuildSource(
        string prefix,
        int uiaUnreadCount,
        int uiaNameCount,
        int ocrCount,
        int badgeCount,
        int mergedCount)
    {
        var parts = new List<string> { prefix };
        if (uiaNameCount > 0)
            parts.Add(uiaUnreadCount > 0 ? "UIA" : "UIA+Names");
        if (ocrCount > 0)
            parts.Add("LeftPanelOCR");
        if (badgeCount > 0)
            parts.Add("GreenBadge");
        if (mergedCount > 0)
            parts.Add($"{mergedCount}Chats");
        return string.Join('+', parts);
    }
}
