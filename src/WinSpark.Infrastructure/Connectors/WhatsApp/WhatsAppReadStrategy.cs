using System.Diagnostics;
using System.Windows.Automation;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppReadStrategy : IWhatsAppReadStrategy
{
    private readonly IUnifiedSelectorRepository _selectorRepository;
    private readonly INotificationMonitorConnector _notificationMonitor;
    private readonly IReadReliabilityEngine _readReliability;
    private readonly IInputDetectionService _inputDetection;
    private readonly IWhatsAppOcrReader _ocrReader;
    private readonly IUnreadBadgeDetector _unreadBadgeDetector;
    private readonly SqliteStrategyMetricStore _metrics;

    public WhatsAppReadStrategy(
        IUnifiedSelectorRepository selectorRepository,
        INotificationMonitorConnector notificationMonitor,
        IReadReliabilityEngine readReliability,
        IInputDetectionService inputDetection,
        IWhatsAppOcrReader ocrReader,
        IUnreadBadgeDetector unreadBadgeDetector,
        SqliteStrategyMetricStore metrics)
    {
        _selectorRepository = selectorRepository;
        _notificationMonitor = notificationMonitor;
        _readReliability = readReliability;
        _inputDetection = inputDetection;
        _ocrReader = ocrReader;
        _unreadBadgeDetector = unreadBadgeDetector;
        _metrics = metrics;
    }

    public async Task<WhatsAppReadResult> ReadMessagesAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return Fail(WhatsAppReadStrategies.DirectUiAutomation, "Window element not found");

        var decision = await _readReliability.GetAdaptiveStrategyOrderAsync(cancellationToken).ConfigureAwait(false);
        foreach (var strategy in decision.StrategyOrder)
        {
            var result = strategy switch
            {
                WhatsAppReadStrategies.DirectUiAutomation => TryDirectMessages(element),
                WhatsAppReadStrategies.SavedSelectors => await TrySelectorMessagesAsync(element, cancellationToken).ConfigureAwait(false),
                WhatsAppReadStrategies.WebViewDescendants => TryWebViewMessages(element),
                WhatsAppReadStrategies.NotificationExtraction => TryNotificationMessages(),
                WhatsAppReadStrategies.ClipboardFallback => TryNotificationMessages(),
                WhatsAppReadStrategies.OcrFallback => await TryOcrMessagesAsync(windowHandle, cancellationToken).ConfigureAwait(false),
                _ => null
            };

            if (result is { Success: true })
            {
                await _readReliability.RecordReadOutcomeAsync(strategy, WhatsAppOperationTrace.Instance.SelectorUsed, true, sw.Elapsed.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(WhatsAppOperationTrace.Instance.SelectorUsed))
                    await _selectorRepository.RecordOutcomeAsync(WhatsAppOperationTrace.Instance.SelectorUsed, true, cancellationToken).ConfigureAwait(false);
                WhatsAppOperationTrace.Instance.LastReadStrategy = strategy;
                return result;
            }

            if (result is not null)
                await _readReliability.RecordReadOutcomeAsync(strategy, null, false, sw.Elapsed.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
        }

        return Fail(WhatsAppReadStrategies.DirectUiAutomation, "No read strategy succeeded");
    }

    public async Task<WhatsAppReadResult> FindInputAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (element is null)
            return Fail(WhatsAppReadStrategies.DirectUiAutomation, "Window element not found");

        var windowTitle = SafeGetWindowTitle(element);
        var detection = await _inputDetection.FindInputAsync(windowHandle, windowTitle, cancellationToken).ConfigureAwait(false);
        if (!detection.Found)
            return Fail(detection.StrategyUsed, detection.Message);

        WhatsAppOperationTrace.Instance.LastInputStrategy = detection.StrategyUsed;
        WhatsAppOperationTrace.Instance.StrategyUsed = detection.StrategyUsed;
        WhatsAppOperationTrace.Instance.SelectorUsed = detection.SelectorId;
        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = detection.StrategyUsed,
            SelectorUsed = detection.SelectorId
        };
    }

    public async Task<WhatsAppReadResult> ReadUnreadCountAsync(long windowHandle, CancellationToken cancellationToken = default)
    {
        var element = AutomationElement.FromHandle(new IntPtr(windowHandle));
        var title = element is null ? string.Empty : SafeGetWindowTitle(element);
        var uiaCount = element is null ? 0 : WhatsAppUiAutomation.ExtractUnreadCount(element);
        if (uiaCount == 0 && !string.IsNullOrWhiteSpace(title))
            uiaCount = CommunicationWindowParser.ExtractUnreadCount(title);
        var notifyCount = _notificationMonitor.EstimateWhatsAppUnread();
        var count = Math.Max(uiaCount, notifyCount);
        if (count == 0)
        {
            var window = new Domain.Models.WindowInfo { Handle = windowHandle, Title = title };
            var badge = await _unreadBadgeDetector.DetectAsync(window, cancellationToken).ConfigureAwait(false);
            if (badge.UnreadConfidence > 0)
                count = badge.UnreadCount;
        }
        var strategy = notifyCount > uiaCount
            ? WhatsAppReadStrategies.NotificationExtraction
            : WhatsAppReadStrategies.DirectUiAutomation;

        await RecordStrategyOutcomeAsync(strategy, count >= 0, cancellationToken).ConfigureAwait(false);
        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = strategy,
            Content = count.ToString()
        };
    }

    public Task RecordStrategyOutcomeAsync(string strategy, bool success, CancellationToken cancellationToken = default) =>
        _metrics.RecordAsync(strategy, success, cancellationToken);

    private static WhatsAppReadResult TryDirectMessages(AutomationElement root)
    {
        var messages = WhatsAppUiAutomation.FindMessagesDirect(root)
            .Where(WhatsAppUiAutomation.IsMeaningfulMessageContent)
            .ToList();
        if (messages.Count == 0)
            return Fail(WhatsAppReadStrategies.DirectUiAutomation, "No messages via direct UIA");

        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = WhatsAppReadStrategies.DirectUiAutomation,
            Content = string.Join("\n", messages.TakeLast(20))
        };
    }

    private static WhatsAppReadResult TryWebViewMessages(AutomationElement root)
    {
        var messages = WhatsAppUiAutomation.FindMessagesWebView(root)
            .Where(WhatsAppUiAutomation.IsMeaningfulMessageContent)
            .ToList();
        if (messages.Count == 0)
            return Fail(WhatsAppReadStrategies.WebViewDescendants, "No messages under WebView");

        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = WhatsAppReadStrategies.WebViewDescendants,
            Content = string.Join("\n", messages.TakeLast(20))
        };
    }

    private WhatsAppReadResult TryNotificationMessages()
    {
        var notifications = _notificationMonitor.GetWhatsAppNotifications(5);
        if (notifications.Count > 0)
        {
            var latest = notifications[0];
            var content = string.IsNullOrWhiteSpace(latest.Preview) ? latest.Title : latest.Preview;
            return new WhatsAppReadResult
            {
                Success = true,
                StrategyUsed = WhatsAppReadStrategies.NotificationExtraction,
                Content = $"{latest.Sender ?? latest.Title}: {content}"
            };
        }

        var preview = _notificationMonitor.GetLatestWhatsAppPreview();
        if (string.IsNullOrWhiteSpace(preview))
            return Fail(WhatsAppReadStrategies.NotificationExtraction, "No WhatsApp notifications captured");

        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = WhatsAppReadStrategies.NotificationExtraction,
            Content = preview
        };
    }

    private async Task<WhatsAppReadResult?> TrySelectorMessagesAsync(AutomationElement root, CancellationToken cancellationToken)
    {
        var selectors = await _selectorRepository.GetOrderedAsync(WinSparkConstants.WhatsAppConnectorId, "messages", cancellationToken).ConfigureAwait(false);
        if (selectors.Count == 0)
            selectors = await _selectorRepository.GetOrderedAsync(WinSparkConstants.WhatsAppConnectorId, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (selectors.Count == 0)
            return Fail(WhatsAppReadStrategies.SavedSelectors, "No saved selectors in ConnectorSelectors");

        foreach (var record in selectors)
        {
            var selector = record.ToUiSelector();
            var match = WhatsAppUiAutomation.FindBySelector(root, selector);
            if (match is null)
            {
                await _selectorRepository.RecordOutcomeAsync(record.SelectorId, false, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var text = WhatsAppUiAutomation.ReadInputText(match) ?? SafeGetName(match);
            if (!WhatsAppUiAutomation.IsMeaningfulMessageContent(text))
            {
                await _selectorRepository.RecordOutcomeAsync(record.SelectorId, false, cancellationToken).ConfigureAwait(false);
                continue;
            }

            WhatsAppOperationTrace.Instance.SelectorUsed = record.SelectorId;
            return new WhatsAppReadResult
            {
                Success = true,
                StrategyUsed = WhatsAppReadStrategies.SavedSelectors,
                SelectorUsed = record.SelectorId,
                Content = text
            };
        }

        return Fail(WhatsAppReadStrategies.SavedSelectors, "No saved message selector matched");
    }

    private static string SafeGetWindowTitle(AutomationElement element)
    {
        try { return element.Current.Name ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static string? SafeGetName(AutomationElement element)
    {
        try { return element.Current.Name; }
        catch { return null; }
    }

    private static ControlType? SafeGetControlType(AutomationElement element)
    {
        try { return element.Current.ControlType; }
        catch { return null; }
    }

    private async Task<WhatsAppReadResult?> TryOcrMessagesAsync(long windowHandle, CancellationToken cancellationToken)
    {
        var window = new Domain.Models.WindowInfo { Handle = windowHandle };
        var context = await _ocrReader.ReadConversationAsync(window, cancellationToken).ConfigureAwait(false);
        var content = context.VisibleMessages.Count > 0
            ? string.Join("\n", context.VisibleMessages)
            : context.LatestMessage;
        if (!WhatsAppUiAutomation.IsMeaningfulMessageContent(content))
            return Fail(WhatsAppReadStrategies.OcrFallback, "OCR found no message text");

        return new WhatsAppReadResult
        {
            Success = true,
            StrategyUsed = WhatsAppReadStrategies.OcrFallback,
            Content = content
        };
    }

    private static WhatsAppReadResult Fail(string strategy, string reason) =>
        new() { Success = false, StrategyUsed = strategy, FailureReason = reason };
}
