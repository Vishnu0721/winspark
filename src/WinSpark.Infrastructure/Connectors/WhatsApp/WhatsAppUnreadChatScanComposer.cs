using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>
/// Merges UIA + left-panel OCR unread rows and validates against green badge hits.
/// </summary>
internal static class WhatsAppUnreadChatScanComposer
{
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
        string? diagnosticImagePath)
    {
        const int yMatchTolerance = 35;
        var merged = new List<WhatsAppSidebarChatInfo>();

        if (greenBadges.Count > 0)
        {
            foreach (var badge in greenBadges.OrderBy(b => b.CenterY))
            {
                var badgeScreenY = screenRect.Top + badge.CenterY;
                var uiaMatch = FindUiaRowNearY(uiaRows, badgeScreenY, yMatchTolerance);
                var ocrMatch = FindOcrRowNearY(ocrSummary.Chats, badge.CenterY, yMatchTolerance);

                var chatName = !string.IsNullOrWhiteSpace(uiaMatch?.ChatName)
                    ? uiaMatch!.ChatName
                    : ocrMatch?.ChatName ?? string.Empty;

                if (string.IsNullOrWhiteSpace(chatName) || !WhatsAppUnreadChatListParser.IsLikelyChatName(chatName))
                    continue;

                if (IsOpenChat(chatName, openChatName))
                    continue;

                var unreadCount = badge.UnreadCount > 0
                    ? badge.UnreadCount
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
        else if (uiaRows.Any(r => r.UnreadCount > 0))
        {
            foreach (var row in uiaRows.Where(r => r.UnreadCount > 0))
            {
                if (IsOpenChat(row.ChatName, openChatName))
                    continue;

                merged.Add(new WhatsAppSidebarChatInfo
                {
                    ChatName = row.ChatName,
                    UnreadCount = row.UnreadCount,
                    ClickScreenX = row.ClickScreenX,
                    ClickScreenY = row.ClickScreenY
                });
            }
        }
        else
        {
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
        }

        merged = Deduplicate(merged);

        var unreadChatCount = navBadgeHint > 0
            ? Math.Max(navBadgeHint, merged.Count)
            : merged.Count > 0 ? merged.Count : ocrSummary.UnreadChatCount;

        if (merged.Count > 0 && unreadChatCount < merged.Count)
            unreadChatCount = merged.Count;

        var source = BuildSource(sourcePrefix, uiaRows.Count, ocrSummary.Chats.Count, greenBadges.Count, merged.Count);
        var hasSignal = unreadChatCount > 0 || merged.Count > 0;

        return new WhatsAppSidebarScanResult
        {
            Success = hasSignal,
            UnreadChatCount = unreadChatCount,
            Chats = merged,
            Source = source,
            RawOcrText = rawOcrText,
            FocusVerified = focused,
            DiagnosticImagePath = diagnosticImagePath,
            FailureReason = hasSignal ? null : "No verified unread chats — keep WhatsApp chat list visible and Refresh."
        };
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
            .OrderBy(x => x.Distance)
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
        int uiaCount,
        int ocrCount,
        int badgeCount,
        int mergedCount)
    {
        var parts = new List<string> { prefix };
        if (uiaCount > 0)
            parts.Add("UIA");
        if (ocrCount > 0)
            parts.Add("LeftPanelOCR");
        if (badgeCount > 0)
            parts.Add("GreenBadge");
        if (mergedCount > 0)
            parts.Add($"{mergedCount}Chats");
        return string.Join('+', parts);
    }
}
