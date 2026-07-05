using System.Text;

using System.Text.RegularExpressions;

using System.Windows.Automation;

using WinSpark.Domain.Utilities;

using Rect = System.Windows.Rect;



namespace WinSpark.Infrastructure.Connectors.WhatsApp;



/// <summary>

/// Reads chat list rows from the WhatsApp left-panel via UI Automation (read-only).

/// </summary>

internal static class WhatsAppChatListUiAutomation

{

    private static readonly Regex BadgeRegex = new(@"^\d{1,3}$", RegexOptions.CultureInvariant);

    private static readonly AutomationPattern LegacyAccessiblePattern = AutomationPattern.LookupById(10018);

    private static readonly Regex TimeRegex = new(@"^\d{1,2}:\d{2}(\s?[AP]M)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);



    internal sealed record UnreadChatRow(

        string ChatName,

        int UnreadCount,

        int ClickScreenX,

        int ClickScreenY,

        string? LastMessagePreview);



    internal static IReadOnlyList<UnreadChatRow> ExtractUnreadChatsFromList(long windowHandle) =>

        ExtractChatListRows(windowHandle, requireUnreadBadge: true);



    /// <summary>

    /// All named list rows (including those without a UIA-visible unread badge) for badge Y-alignment merge.

    /// </summary>

    internal static IReadOnlyList<UnreadChatRow> ExtractChatListRowsForMerge(long windowHandle) =>

        ExtractChatListRows(windowHandle, requireUnreadBadge: false);



    internal static string ResolveBestPickableLabel(AutomationElement element)
    {
        string? best = null;
        foreach (var candidate in EnumeratePickableNameCandidates(element))
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            best = best is null
                ? candidate
                : WhatsAppChatNameRules.PreferLongerPickerLabel(best, candidate);
        }

        return best ?? string.Empty;
    }



    private static IEnumerable<string> EnumeratePickableNameCandidates(AutomationElement element)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in CollectRawPickableCandidates(element))
        {
            if (!seen.Add(raw))
                continue;

            yield return raw;
        }
    }

    private static IEnumerable<string> CollectRawPickableCandidates(AutomationElement element)
    {
        foreach (var candidate in GetTextCandidates(element))
        {
            var cleaned = TryCleanPickableCandidate(candidate);
            if (cleaned is not null)
                yield return cleaned;
        }

        foreach (var entry in CollectDescendantNameEntries(element))
        {
            var cleaned = TryCleanPickableCandidate(entry.Name);
            if (cleaned is not null)
                yield return cleaned;
        }

        var legacy = TryGetLegacyAccessible(element);
        if (!string.IsNullOrWhiteSpace(legacy?.Name))
        {
            var cleaned = TryCleanPickableCandidate(legacy.Name);
            if (cleaned is not null)
                yield return cleaned;
        }
    }

    private static string? TryCleanPickableCandidate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        if (BadgeRegex.IsMatch(trimmed) || TimeRegex.IsMatch(trimmed))
            return null;

        if (!WhatsAppUnreadChatListParser.IsLikelyChatName(trimmed) &&
            !IsFallbackChatNameSegment(trimmed))
        {
            return null;
        }

        var cleaned = WhatsAppUnreadChatListParser.CleanChatName(trimmed);
        if (string.IsNullOrWhiteSpace(cleaned) ||
            !WhatsAppChatNameRules.IsPickableChatName(cleaned))
        {
            return null;
        }

        return cleaned;
    }



    internal sealed record SearchResultRow(string ChatName, int ClickScreenX, int ClickScreenY, bool ActivatedViaUia);



    /// <summary>

    /// First chat-list row below search filters whose name matches the requested group.

    /// Prefers UIA invoke/select on the row; otherwise returns a left-side click point on the row.

    /// </summary>

    internal static SearchResultRow? TryFindFirstSearchResultRow(

        long windowHandle,

        double minScreenY,

        string expectedGroupName)

    {

        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(expectedGroupName))

            return null;



        try

        {

            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));

            if (root is null)

                return null;



            var windowRect = SafeRect(root);

            if (windowRect.Width <= 0 || windowRect.Height <= 0)

                return null;



            var messagesSectionMinY = FindSearchMessagesSectionMinY(root, windowRect, minScreenY);
            var listItems = FindSearchResultListItems(root, windowRect, minScreenY)
                .Where(item =>
                {
                    var rect = SafeRect(item);
                    return messagesSectionMinY <= 0 || rect.Y + 2 < messagesSectionMinY - 8;
                })
                .ToList();

            SearchResultRow? best = null;
            var bestScore = 0d;

            foreach (var item in listItems)
            {
                var rect = SafeRect(item);
                if (!IsSearchResultRowShape(rect, minScreenY))
                    continue;

                var parsed = TryParseListItem(item, windowRect, requireUnreadBadge: false);
                if (parsed is null || IsSearchUiNoise(parsed.ChatName))
                    continue;

                if (!NamesMatchSearchResult(expectedGroupName, parsed.ChatName))
                    continue;

                var score = VisualChatDetector.ChatNameMatchConfidence(parsed.ChatName, expectedGroupName);
                if (score < bestScore)
                    continue;

                var (clickX, clickY) = GetSearchResultClickPoint(rect);
                best = new SearchResultRow(parsed.ChatName, clickX, clickY, ActivatedViaUia: false);
                bestScore = score;

                if (string.Equals(parsed.ChatName.Trim(), expectedGroupName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return best;
            }

            return best;

        }

        catch

        {

            return null;

        }

    }



    /// <summary>
    /// Opens the matching Chats search row — invoke, click+Enter, double-click until compose appears.
    /// </summary>
    internal static bool TryOpenSearchResultRow(long windowHandle, double minScreenY, string expectedGroupName)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(expectedGroupName))
            return false;

        if (!TryFindBestSearchResultListItem(windowHandle, minScreenY, expectedGroupName, out var item, out var clickX, out var clickY))
            return false;

        if (!WhatsAppKeyboardAutomation.FocusWindow(windowHandle))
            return false;

        if (TryActivateListItem(item) &&
            WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 1800))
        {
            return true;
        }

        if (TrySelectSearchListItem(item))
        {
            WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D);
            if (WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 1800))
                return true;
        }

        if (WhatsAppMouseHelper.TryClickWhatsAppWindow(windowHandle, clickX, clickY))
        {
            Thread.Sleep(200);
            WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D);
            if (WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 2000))
                return true;
        }

        if (WhatsAppMouseHelper.TryDoubleClickWhatsAppWindow(windowHandle, clickX, clickY) &&
            WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 2500))
        {
            return true;
        }

        WhatsAppKeyboardAutomation.SendVirtualKeyPublic(0x0D);
        return WhatsAppConversationStateHelper.WaitForVisibleComposeInput(windowHandle, 2500);
    }



    private static bool TryFindBestSearchResultListItem(
        long windowHandle,
        double minScreenY,
        string expectedGroupName,
        out AutomationElement item,
        out int clickX,
        out int clickY)
    {
        item = null!;
        clickX = 0;
        clickY = 0;

        try
        {
            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (root is null)
                return false;

            var windowRect = SafeRect(root);
            if (windowRect.Width <= 0 || windowRect.Height <= 0)
                return false;

            var messagesSectionMinY = FindSearchMessagesSectionMinY(root, windowRect, minScreenY);
            var listItems = FindSearchResultListItems(root, windowRect, minScreenY)
                .Where(candidate =>
                {
                    var rect = SafeRect(candidate);
                    return messagesSectionMinY <= 0 || rect.Y + 2 < messagesSectionMinY - 8;
                })
                .ToList();

            AutomationElement? bestItem = null;
            var bestScore = 0d;
            var bestClickX = 0;
            var bestClickY = 0;

            foreach (var candidate in listItems)
            {
                var rect = SafeRect(candidate);
                if (!IsSearchResultRowShape(rect, minScreenY))
                    continue;

                var parsed = TryParseListItem(candidate, windowRect, requireUnreadBadge: false);
                if (parsed is null || IsSearchUiNoise(parsed.ChatName))
                    continue;

                if (!NamesMatchSearchResult(expectedGroupName, parsed.ChatName))
                    continue;

                var score = VisualChatDetector.ChatNameMatchConfidence(parsed.ChatName, expectedGroupName);
                if (score < bestScore)
                    continue;

                var point = GetSearchResultClickPoint(rect);
                bestItem = candidate;
                bestScore = score;
                bestClickX = point.X;
                bestClickY = point.Y;

                if (string.Equals(parsed.ChatName.Trim(), expectedGroupName.Trim(), StringComparison.OrdinalIgnoreCase))
                    break;
            }

            if (bestItem is null)
                return false;

            item = bestItem;
            clickX = bestClickX;
            clickY = bestClickY;
            return true;
        }
        catch
        {
            return false;
        }
    }



    private static bool TrySelectSearchListItem(AutomationElement item)
    {
        try
        {
            if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selectPattern) &&
                selectPattern is SelectionItemPattern selection)
            {
                selection.Select();
                return true;
            }
        }
        catch { /* WebView may reject patterns */ }

        return false;
    }



    private static List<AutomationElement> FindSearchResultListItems(

        AutomationElement root,

        Rect windowRect,

        double minScreenY)

    {

        var maxLeftPanelX = windowRect.X + windowRect.Width * 0.42;

        var items = new List<AutomationElement>();

        var queue = new Queue<(AutomationElement Element, int Depth)>();

        queue.Enqueue((root, 0));



        while (queue.Count > 0)

        {

            var (element, depth) = queue.Dequeue();

            if (depth > 24)

                continue;



            if (SafeControlType(element) == ControlType.ListItem)

            {

                var rect = SafeRect(element);

                if (rect.Width >= 100 &&

                    rect.X <= maxLeftPanelX &&

                    IsSearchResultRowShape(rect, minScreenY))

                {

                    items.Add(element);

                }

            }



            AutomationElementCollection? children = null;

            try { children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }

            catch { continue; }



            if (children is null)

                continue;



            foreach (AutomationElement child in children)

                queue.Enqueue((child, depth + 1));

        }



        return items

            .GroupBy(i => SafeRect(i).Y, (y, g) => g.OrderByDescending(e => SafeRect(e).Height).First())

            .OrderBy(i => SafeRect(i).Y)

            .ToList();

    }



    private static bool IsSearchResultRowShape(Rect rect, double minScreenY) =>

        rect.Y + 2 >= minScreenY &&

        rect.Height is >= 44 and <= 100 &&

        rect.Width >= 100;



    private static double FindSearchMessagesSectionMinY(AutomationElement root, Rect windowRect, double minScreenY)
    {
        var maxLeftPanelX = windowRect.X + windowRect.Width * 0.42;
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (element, depth) = queue.Dequeue();
            if (depth > 24)
                continue;

            var name = SafeName(element);
            if (!string.IsNullOrWhiteSpace(name) &&
                name.Trim().Equals("Messages", StringComparison.OrdinalIgnoreCase))
            {
                var rect = SafeRect(element);
                if (rect.X <= maxLeftPanelX && rect.Y + 2 >= minScreenY)
                    return rect.Y;
            }

            AutomationElementCollection? children = null;
            try { children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
            catch { continue; }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue((child, depth + 1));
        }

        return 0;
    }



    private static (int X, int Y) GetSearchResultClickPoint(Rect rect)

    {

        var x = (int)Math.Round(rect.X + Math.Min(72, Math.Max(36, rect.Width * 0.18)));

        var y = (int)Math.Round(rect.Y + rect.Height / 2.0);

        return (x, y);

    }



    private static bool TryActivateListItem(AutomationElement item)

    {

        try

        {

            if (item.TryGetCurrentPattern(InvokePattern.Pattern, out var invokePattern) &&

                invokePattern is InvokePattern invoke)

            {

                invoke.Invoke();

                return true;

            }



            if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selectPattern) &&

                selectPattern is SelectionItemPattern selection)

            {

                selection.Select();

                return true;

            }

        }

        catch { /* WebView may reject patterns */ }



        return false;

    }

    /// <summary>UIA invoke/select on a visible sidebar row — more reliable than coordinate clicks on WebView2.</summary>
    internal static bool TryActivateChatRowByName(long windowHandle, string expectedChatName)
    {
        if (windowHandle <= 0 || string.IsNullOrWhiteSpace(expectedChatName))
            return false;

        try
        {
            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (root is null)
                return false;

            var windowRect = SafeRect(root);
            if (windowRect.Width <= 0 || windowRect.Height <= 0)
                return false;

            foreach (var item in FindChatListItems(root, windowRect))
            {
                var parsed = TryParseListItem(item, windowRect, requireUnreadBadge: false);
                if (parsed is null || IsSearchUiNoise(parsed.ChatName))
                    continue;

                if (!WhatsAppUnreadChatListParser.NamesMatch(expectedChatName, parsed.ChatName) &&
                    !WhatsAppChatNameRules.ChatNamesMatch(expectedChatName, parsed.ChatName))
                {
                    continue;
                }

                if (TryActivateListItem(item))
                    return true;
            }
        }
        catch
        {
            /* WebView may reject patterns */
        }

        return false;
    }



    private static bool IsSearchUiNoise(string? name)

    {

        if (string.IsNullOrWhiteSpace(name))

            return true;



        var trimmed = name.Trim();

        if (trimmed.Length is 0 or 1)

            return true;



        if (trimmed.Equals("Chats", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Messages", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("All", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Favourites", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Favorites", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Groups", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Search", StringComparison.OrdinalIgnoreCase) ||

            trimmed.Equals("Unread", StringComparison.OrdinalIgnoreCase))

        {

            return true;

        }



        return trimmed.StartsWith("Groups ", StringComparison.OrdinalIgnoreCase);

    }



    private static bool NamesMatchSearchResult(string expected, string candidate) =>

        WhatsAppUnreadChatListParser.NamesMatch(expected, candidate) ||

        WhatsAppChatNameRules.ChatNamesMatch(expected, candidate);



    internal static string DescribeListItemDiagnostics(long windowHandle) =>

        BuildListItemChildDebugLog(windowHandle);



    /// <summary>

    /// Temporary diagnostics: logs raw descendant names per ListItem before merge logic.

    /// </summary>

    internal static string BuildListItemChildDebugLog(long windowHandle)

    {

        if (windowHandle <= 0)

            return "UIA: invalid handle";



        try

        {

            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));

            if (root is null)

                return "UIA: root element unavailable";



            var windowRect = SafeRect(root);

            if (windowRect.Width <= 0 || windowRect.Height <= 0)

                return "UIA: window bounds empty";



            var listItems = FindChatListItems(root, windowRect);

            if (listItems.Count == 0)

                return "UIA: no ListItem elements in left panel";



            var builder = new StringBuilder();

            builder.AppendLine($"UIA ListItem child walk ({listItems.Count} rows):");



            var index = 0;

            foreach (var item in listItems.Take(24))

            {

                var entries = CollectDescendantNameEntries(item);

                var legacy = entries.Count == 0 ? TryGetLegacyAccessible(item) : null;

                builder.Append(FormatListItemChildDebugLine(index, entries, legacy));

                builder.AppendLine();

                index++;

            }



            return builder.ToString().TrimEnd();

        }

        catch (Exception ex)

        {

            return $"UIA diagnostics failed: {ex.Message}";

        }

    }



    private static IReadOnlyList<UnreadChatRow> ExtractChatListRows(long windowHandle, bool requireUnreadBadge)

    {

        if (windowHandle <= 0)

            return [];



        try

        {

            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));

            if (root is null)

                return [];



            var windowRect = SafeRect(root);

            if (windowRect.Width <= 0 || windowRect.Height <= 0)

                return [];



            var listItems = FindChatListItems(root, windowRect);

            var rows = new List<UnreadChatRow>();



            foreach (var item in listItems)

            {

                var parsed = TryParseListItem(item, windowRect, requireUnreadBadge);

                if (parsed is not null)

                    rows.Add(parsed);

            }



            return DeduplicateRows(rows);

        }

        catch

        {

            return [];

        }

    }



    private static List<AutomationElement> FindChatListItems(AutomationElement root, Rect windowRect)

    {

        var maxLeftPanelX = windowRect.X + windowRect.Width * 0.42;

        var minListY = windowRect.Y + windowRect.Height * 0.12;



        var items = new List<AutomationElement>();

        var queue = new Queue<(AutomationElement Element, int Depth)>();

        queue.Enqueue((root, 0));



        while (queue.Count > 0)

        {

            var (element, depth) = queue.Dequeue();

            if (depth > 24)

                continue;



            var type = SafeControlType(element);

            if (type == ControlType.ListItem ||

                (type == ControlType.List && depth > 2))

            {

                if (type == ControlType.ListItem)

                {

                    var rect = SafeRect(element);

                    if (rect.Width > 20 && rect.Height > 16 &&

                        rect.X <= maxLeftPanelX &&

                        rect.Y >= minListY)

                    {

                        items.Add(element);

                    }

                }

            }



            AutomationElementCollection? children = null;

            try { children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }

            catch { continue; }



            if (children is null)

                continue;



            foreach (AutomationElement child in children)

                queue.Enqueue((child, depth + 1));

        }



        return items

            .GroupBy(i => SafeRect(i).Y, (y, g) => g.OrderByDescending(e => SafeRect(e).Height).First())

            .OrderBy(i => SafeRect(i).Y)

            .ToList();

    }



    private static UnreadChatRow? TryParseListItem(AutomationElement item, Rect windowRect, bool requireUnreadBadge)

    {

        var rect = SafeRect(item);

        if (rect.Width <= 0 || rect.Height <= 0)

            return null;



        var entries = CollectDescendantNameEntries(item);

        var names = entries.Select(e => e.Name).ToList();

        var legacy = TryGetLegacyAccessible(item);

        if (legacy?.Name is { Length: > 0 } legacyName)
            names.Add(legacyName.Trim());



        if (names.Count == 0 && legacy is not null)

            return null;



        var unreadCount = ExtractUnreadCountFromEntries(entries);

        if (unreadCount <= 0)

            unreadCount = ExtractUnreadCountFromTexts(names);



        if (requireUnreadBadge && unreadCount <= 0)

            return null;



        var chatName = ResolveChatNameFromIndexed(names);

        if (string.IsNullOrWhiteSpace(chatName))

            return null;



        var preview = ResolvePreviewFromIndexed(names, chatName, legacy);



        return new UnreadChatRow(

            chatName,

            unreadCount,

            (int)Math.Round(rect.X + rect.Width * 0.35),

            (int)Math.Round(rect.Y + rect.Height / 2.0),

            preview);

    }



    private static string ResolveChatNameFromIndexed(IReadOnlyList<string> names)

    {

        string? best = null;

        foreach (var raw in names)

        {

            var cleaned = TryCleanPickableCandidate(raw);

            if (cleaned is null)

                continue;



            best = best is null

                ? cleaned

                : WhatsAppChatNameRules.PreferLongerPickerLabel(best, cleaned);

        }



        return best ?? string.Empty;

    }



    private static string? ResolvePreviewFromIndexed(

        IReadOnlyList<string> names,

        string chatName,

        LegacyAccessibleText? legacy)

    {

        if (legacy?.Description is { Length: > 0 } legacyPreview &&

            !WhatsAppUnreadChatListParser.NamesMatch(chatName, legacyPreview))

        {

            return legacyPreview.Trim();

        }



        if (names.Count > 1)

        {

            var second = names[1].Trim();

            if (!BadgeRegex.IsMatch(second) &&

                !TimeRegex.IsMatch(second) &&

                !WhatsAppUnreadChatListParser.NamesMatch(chatName, second) &&

                second.Length >= 2)

            {

                return second;

            }

        }



        return ExtractMessagePreview(names, chatName);

    }



    private static string FormatListItemChildDebugLine(

        int index,

        IReadOnlyList<DescendantNameEntry> entries,

        LegacyAccessibleText? legacy)

    {

        if (entries.Count == 0 && legacy is null)

            return $"[ListItem {index}] (no descendant names)";



        var builder = new StringBuilder();

        builder.Append($"[ListItem {index}]");



        for (var i = 0; i < entries.Count && i < 8; i++)

            builder.Append($" Child{i}=\"{entries[i].Name}\"");



        if (entries.Count == 0 && legacy is not null)

        {

            builder.Append($" LegacyName=\"{legacy.Name ?? string.Empty}\"");

            if (!string.IsNullOrWhiteSpace(legacy.Description))

                builder.Append($" LegacyDescription=\"{legacy.Description}\"");

        }



        return builder.ToString();

    }



    private sealed record DescendantNameEntry(string Name, bool IsOffscreen);



    private sealed record LegacyAccessibleText(string? Name, string? Description);



    private static List<DescendantNameEntry> CollectDescendantNameEntries(AutomationElement listItem)

    {

        var results = new List<DescendantNameEntry>();



        AutomationElementCollection? descendants = null;

        try

        {

            descendants = listItem.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);

        }

        catch

        {

            return results;

        }



        if (descendants is null)

            return results;



        foreach (AutomationElement descendant in descendants)

        {

            var name = SafeName(descendant);

            if (string.IsNullOrWhiteSpace(name))

                continue;



            results.Add(new DescendantNameEntry(name.Trim(), SafeIsOffscreen(descendant)));

        }



        return results;

    }



    private static int ExtractUnreadCountFromEntries(IReadOnlyList<DescendantNameEntry> entries)

    {

        var best = 0;

        foreach (var entry in entries)

        {

            if (entry.IsOffscreen)

                continue;



            var trimmed = entry.Name.Trim();

            if (!BadgeRegex.IsMatch(trimmed) || !int.TryParse(trimmed, out var n) || n is <= 0 or > 999)

                continue;



            if (n > best)

                best = n;

        }



        return best;

    }



    private static int ExtractUnreadCountFromTexts(IReadOnlyList<string> texts)

    {

        var best = 0;

        foreach (var text in texts)

        {

            var trimmed = text.Trim();

            if (!BadgeRegex.IsMatch(trimmed) || !int.TryParse(trimmed, out var n) || n is <= 0 or > 999)

                continue;



            if (n > best)

                best = n;

        }



        return best;

    }



    private static string ExtractChatName(IReadOnlyList<string> texts)

    {

        foreach (var text in texts)

        {

            var trimmed = text.Trim();

            if (!WhatsAppUnreadChatListParser.IsLikelyChatName(trimmed))

                continue;



            if (BadgeRegex.IsMatch(trimmed))

                continue;



            return WhatsAppUnreadChatListParser.CleanChatName(trimmed);

        }



        foreach (var text in texts)

        {

            var trimmed = text.Trim();

            if (!IsFallbackChatNameSegment(trimmed))

                continue;



            return WhatsAppUnreadChatListParser.CleanChatName(trimmed);

        }



        return string.Empty;

    }



    private static string? ExtractMessagePreview(IReadOnlyList<string> texts, string chatName)

    {

        var foundName = false;

        foreach (var text in texts)

        {

            var trimmed = text.Trim();

            if (trimmed.Equals(chatName, StringComparison.OrdinalIgnoreCase) ||

                WhatsAppUnreadChatListParser.NamesMatch(chatName, trimmed))

            {

                foundName = true;

                continue;

            }



            if (!foundName)

                continue;



            if (BadgeRegex.IsMatch(trimmed) || TimeRegex.IsMatch(trimmed))

                continue;

            if (WhatsAppUnreadChatListParser.IsLikelyChatName(trimmed))

                continue;

            if (trimmed.Length < 2)

                continue;



            return trimmed;

        }



        return null;

    }



    private static List<string> CollectOrderedTextSegments(AutomationElement element, int maxDepth)

    {

        var segments = new List<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        CollectOrderedTextRecursive(element, segments, seen, 0, maxDepth);

        return segments;

    }



    private static void CollectOrderedTextRecursive(

        AutomationElement element,

        List<string> segments,

        HashSet<string> seen,

        int depth,

        int maxDepth)

    {

        if (depth > maxDepth)

            return;



        foreach (var candidate in GetTextCandidates(element))

        {

            if (seen.Add(candidate))

                segments.Add(candidate);

        }



        AutomationElementCollection? children = null;

        try { children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }

        catch { return; }



        if (children is null)

            return;



        foreach (AutomationElement child in children)

            CollectOrderedTextRecursive(child, segments, seen, depth + 1, maxDepth);

    }



    private static IEnumerable<string> GetTextCandidates(AutomationElement element)

    {

        foreach (var candidate in EnumerateTextCandidates(element))

        {

            if (IsCollectibleText(candidate))

                yield return candidate.Trim();

        }

    }



    private static IEnumerable<string> EnumerateTextCandidates(AutomationElement element)

    {

        var name = SafeName(element);

        if (!string.IsNullOrWhiteSpace(name))

            yield return name;



        var value = TryGetValue(element);

        if (!string.IsNullOrWhiteSpace(value) &&

            !string.Equals(value, name, StringComparison.Ordinal))

        {

            yield return value;

        }



        var legacy = TryGetLegacyName(element);

        if (!string.IsNullOrWhiteSpace(legacy) &&

            !string.Equals(legacy, name, StringComparison.OrdinalIgnoreCase) &&

            !string.Equals(legacy, value, StringComparison.OrdinalIgnoreCase))

        {

            yield return legacy;

        }

    }



    private static bool IsCollectibleText(string? text)

    {

        if (string.IsNullOrWhiteSpace(text))

            return false;



        var trimmed = text.Trim();

        if (trimmed.Length is < 1 or > 200)

            return false;



        if (WhatsAppUiAutomation.IsMeaningfulMessageContent(trimmed))

            return true;



        if (BadgeRegex.IsMatch(trimmed) || TimeRegex.IsMatch(trimmed))

            return true;



        return IsFallbackChatNameSegment(trimmed);

    }



    private static bool IsFallbackChatNameSegment(string text)

    {

        if (string.IsNullOrWhiteSpace(text))

            return false;



        var trimmed = text.Trim();

        if (trimmed.Length is < 2 or > 64)

            return false;

        if (BadgeRegex.IsMatch(trimmed) || TimeRegex.IsMatch(trimmed))

            return false;

        if (trimmed.All(char.IsDigit))

            return false;



        var lower = trimmed.ToLowerInvariant();

        if (lower is "search" or "chats" or "whatsapp" or "chrome legacy window" or "webview")

            return false;



        return true;

    }



    private static List<UnreadChatRow> DeduplicateRows(IReadOnlyList<UnreadChatRow> rows) =>

        rows

            .GroupBy(r => r.ChatName, StringComparer.OrdinalIgnoreCase)

            .Select(g => g.OrderByDescending(r => r.UnreadCount).First())

            .OrderBy(r => r.ClickScreenY)

            .ToList();



    private static Rect SafeRect(AutomationElement element)

    {

        try { return element.Current.BoundingRectangle; }

        catch { return Rect.Empty; }

    }



    private static ControlType? SafeControlType(AutomationElement element)

    {

        try { return element.Current.ControlType; }

        catch { return null; }

    }



    private static string? SafeName(AutomationElement element)

    {

        try { return element.Current.Name; }

        catch { return null; }

    }



    private static string? TryGetValue(AutomationElement element)

    {

        try

        {

            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern valuePattern)

                return valuePattern.Current.Value;

        }

        catch { /* ignore */ }



        return null;

    }



    private static string? TryGetLegacyName(AutomationElement element) =>

        TryGetLegacyAccessible(element)?.Name;



    private static LegacyAccessibleText? TryGetLegacyAccessible(AutomationElement element)

    {

        try

        {

            if (!element.TryGetCurrentPattern(LegacyAccessiblePattern, out var patternObj) || patternObj is null)

                return null;



            var current = patternObj.GetType().GetProperty("Current")?.GetValue(patternObj);

            if (current is null)

                return null;



            var currentType = current.GetType();

            var name = currentType.GetProperty("Name")?.GetValue(current) as string;

            var description = currentType.GetProperty("Description")?.GetValue(current) as string;

            return new LegacyAccessibleText(name, description);

        }

        catch { /* ignore */ }



        return null;

    }



    private static bool SafeIsOffscreen(AutomationElement element)

    {

        try { return element.Current.IsOffscreen; }

        catch { return false; }

    }

}


