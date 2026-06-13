using System.Diagnostics;
using System.Windows.Automation;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class InputDetectionService : IInputDetectionService
{
    private static readonly string[] KnownAutomationIds =
    [
        "messageInput",
        "message-input",
        "compose-input",
        "input"
    ];

    private readonly IUnifiedSelectorRepository _selectorRepository;
    private readonly IAutomationThreadManager _staManager;
    private readonly IWhatsAppConnectorAnalytics _analytics;

    public InputDetectionService(
        IUnifiedSelectorRepository selectorRepository,
        IAutomationThreadManager staManager,
        IWhatsAppConnectorAnalytics analytics)
    {
        _selectorRepository = selectorRepository;
        _staManager = staManager;
        _analytics = analytics;
    }

    public async Task<InputDetectionResult> FindInputAsync(long windowHandle, string windowTitle, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        await _selectorRepository.EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var selectors = await _selectorRepository.GetOrderedAsync(WinSparkConstants.WhatsAppConnectorId, "input", cancellationToken).ConfigureAwait(false);
        if (selectors.Count == 0)
            selectors = await _selectorRepository.GetOrderedAsync(WinSparkConstants.WhatsAppConnectorId, cancellationToken: cancellationToken).ConfigureAwait(false);

        var requireCompose = WhatsAppChatDetector.IsGenericWhatsAppTitle(windowTitle);
        var result = await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (root is null)
                return Fail("Window automation root not found", sw);

            foreach (var record in selectors)
            {
                var selector = record.ToUiSelector();
                var match = WhatsAppUiAutomation.FindBySelector(root, selector);
                if (match is null)
                    continue;
                if (requireCompose && !WhatsAppUiAutomation.IsComposeInput(match))
                    continue;

                return Found("SavedSelectors", record.SelectorId, SafeName(match), sw);
            }

            foreach (var autoId in KnownAutomationIds)
            {
                var match = WhatsAppUiAutomation.FindBySelector(root, new UiControlSelector { AutomationId = autoId });
                if (match is not null && (!requireCompose || WhatsAppUiAutomation.IsComposeInput(match)))
                    return Found("KnownAutomationId", null, SafeName(match), sw);
            }

            var webView = WhatsAppUiAutomation.FindComposeInput(root) ?? WhatsAppUiAutomation.FindInputWebView(root);
            if (webView is not null && (!requireCompose || WhatsAppUiAutomation.IsComposeInput(webView)))
                return Found("WebViewDescendants", null, SafeName(webView), sw);

            var edit = WhatsAppUiAutomation.FindInputDirect(root);
            if (edit is not null && (!requireCompose || WhatsAppUiAutomation.IsComposeInput(edit)))
                return Found("EditControls", null, SafeName(edit), sw);

            var focusable = FindFocusableTextControl(root);
            if (focusable is not null && (!requireCompose || WhatsAppUiAutomation.IsComposeInput(focusable)))
                return Found("FocusableTextControls", null, SafeName(focusable), sw);

            var deepCompose = WhatsAppUiAutomation.FindComposeInputDeep(root);
            if (deepCompose is not null && (!requireCompose || WhatsAppUiAutomation.IsComposeInput(deepCompose)))
                return Found("DeepDescendants", null, SafeName(deepCompose), sw);

            if (WhatsAppUiAutomation.HasWebView(root) &&
                WhatsAppKeyboardAutomation.IsAvailable(windowHandle, webViewLoaded: true))
                return Found(WhatsAppKeyboardAutomation.StrategyName, null, "compose via keyboard", sw);

            return Fail("Message input not found", sw);
        }, cancellationToken).ConfigureAwait(false);

        await _analytics.RecordOperationAsync("input", result.Found, result.StrategyUsed, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(result.SelectorId))
        {
            await _selectorRepository.RecordOutcomeAsync(result.SelectorId, result.Found, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static InputDetectionResult Found(string strategy, string? selectorId, string? name, Stopwatch sw) => new()
    {
        Found = true,
        StrategyUsed = strategy,
        SelectorId = selectorId,
        MatchedName = name,
        DurationMs = sw.Elapsed.TotalMilliseconds,
        Message = "Input found"
    };

    private static InputDetectionResult Fail(string message, Stopwatch sw) => new()
    {
        Found = false,
        DurationMs = sw.Elapsed.TotalMilliseconds,
        Message = message
    };

    private static string? SafeName(AutomationElement element)
    {
        try { return element.Current.Name; }
        catch { return null; }
    }

    private static AutomationElement? FindFocusableTextControl(AutomationElement root)
    {
        var queue = new Queue<AutomationElement>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var element = queue.Dequeue();
            try
            {
                if (element.Current.IsKeyboardFocusable)
                {
                    var controlType = element.Current.ControlType.ProgrammaticName;
                    if (controlType.Contains("Edit", StringComparison.OrdinalIgnoreCase) ||
                        controlType.Contains("Document", StringComparison.OrdinalIgnoreCase) ||
                        controlType.Contains("Text", StringComparison.OrdinalIgnoreCase))
                        return element;
                }
            }
            catch
            {
                // Skip inaccessible nodes.
            }

            AutomationElementCollection? children = null;
            try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { continue; }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue(child);
        }

        return null;
    }
}
