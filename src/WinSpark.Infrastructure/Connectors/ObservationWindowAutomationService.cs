using Microsoft.Extensions.Logging;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Connectors.App;
using WinSpark.Infrastructure.Connectors.Browser;

namespace WinSpark.Infrastructure.Connectors;

public sealed class ObservationWindowAutomationService : IObservationWindowAutomationService
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(400);

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IWindowActionService _windowActions;
    private readonly IAutomationThreadManager _automationThreadManager;
    private readonly ILogger<ObservationWindowAutomationService> _logger;

    public ObservationWindowAutomationService(
        IWindowDiscoveryEngine discoveryEngine,
        IWindowActionService windowActions,
        IAutomationThreadManager automationThreadManager,
        ILogger<ObservationWindowAutomationService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _windowActions = windowActions;
        _automationThreadManager = automationThreadManager;
        _logger = logger;
    }

    public Task<ObservationActionResult> SelectBrowserTabAsync(
        long windowHandle,
        string tabTitle,
        CancellationToken cancellationToken = default) =>
        RunBrowserActionAsync(
            windowHandle,
            () => BrowserWindowAutomation.TrySelectTab(windowHandle, tabTitle),
            $"Switched to tab \"{tabTitle}\".",
            $"Could not switch to tab \"{tabTitle}\". Run Monitor first, then try again.",
            cancellationToken);

    public Task<ObservationActionResult> NavigateBrowserAsync(
        long windowHandle,
        string urlOrSearch,
        CancellationToken cancellationToken = default) =>
        RunBrowserActionAsync(
            windowHandle,
            () => BrowserWindowAutomation.TryNavigate(windowHandle, urlOrSearch),
            "Navigation sent to Chrome.",
            "Could not navigate — keep Chrome visible and try Monitor first.",
            cancellationToken);

    public Task<ObservationActionResult> ExecuteBrowserCommandAsync(
        long windowHandle,
        string userInput,
        CancellationToken cancellationToken = default)
    {
        var command = ObservationActionRules.ParseBrowserCommand(userInput);
        return command.Kind switch
        {
            Domain.Enums.ObservationBrowserCommandKind.ClickPageElement =>
                ClickBrowserPageElementAsync(windowHandle, command.Target, cancellationToken),
            _ => NavigateBrowserAsync(windowHandle, command.Target, cancellationToken)
        };
    }

    public Task<ObservationActionResult> ClickBrowserPageElementAsync(
        long windowHandle,
        string elementLabel,
        CancellationToken cancellationToken = default) =>
        RunBrowserClickActionAsync(windowHandle, elementLabel, cancellationToken);

    public Task<ObservationActionResult> InvokeBrowserControlAsync(
        long windowHandle,
        string controlLabel,
        CancellationToken cancellationToken = default) =>
        RunBrowserActionAsync(
            windowHandle,
            () => BrowserWindowAutomation.TryInvokeControl(windowHandle, controlLabel),
            $"Action \"{controlLabel}\" sent.",
            $"Could not run \"{controlLabel}\". Run Monitor first to refresh snapshot.",
            cancellationToken);

    public Task<ObservationActionResult> InvokeAppControlAsync(
        long windowHandle,
        string controlLabel,
        CancellationToken cancellationToken = default) =>
        RunAppActionAsync(
            windowHandle,
            () => AppWindowAutomation.TryInvokeControl(windowHandle, controlLabel),
            $"Action \"{controlLabel}\" completed.",
            $"Could not run \"{controlLabel}\" — try Monitor again with {controlLabel} visible in the app.",
            cancellationToken);

    public Task<ObservationActionResult> OpenOutlookLatestUnreadAsync(
        long windowHandle,
        CancellationToken cancellationToken = default) =>
        RunAppActionAsync(
            windowHandle,
            () => AppWindowAutomation.TryOpenLatestUnread(windowHandle),
            "Opened latest unread Outlook message.",
            "Could not locate an unread message. In Outlook, keep the message list visible and run Monitor again.",
            cancellationToken);

    public Task<ObservationActionResult> CreateOutlookDraftAsync(
        long windowHandle,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken = default) =>
        RunAppActionAsync(
            windowHandle,
            () => AppWindowAutomation.TryCreateDraft(to, subject, body),
            "Draft composer opened (no auto-send). Review and send manually in Outlook.",
            "Could not open draft composer. Check default mail app and try again.",
            cancellationToken);

    public Task<OutlookMailCaptureResult> CaptureOutlookSelectedMailAsync(
        long windowHandle,
        CancellationToken cancellationToken = default) =>
        RunOutlookCaptureActionAsync(windowHandle, cancellationToken);

    public Task<ObservationActionResult> SendOutlookDraftAsync(
        long windowHandle,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken = default) =>
        RunAppActionAsync(
            windowHandle,
            () => AppWindowAutomation.TrySendDraftWithCtrlEnter(to, subject, body),
            "Approval accepted. Send shortcut triggered in Outlook draft.",
            "Could not complete approved send. Keep Outlook visible and try again.",
            cancellationToken);

    private async Task<ObservationActionResult> RunBrowserActionAsync(
        long windowHandle,
        Func<bool> action,
        string successMessage,
        string failureMessage,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "No browser window selected."
            };
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ActionTimeout);

        var previousForeground = BrowserForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = BrowserForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);

        var activated = await BrowserForegroundHelper
            .ActivateBrowserAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        if (!activated)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Could not activate browser — restore the window and try again."
            };
        }

        try
        {
            var success = await _automationThreadManager
                .InvokeAsync(action, timeoutCts.Token)
                .ConfigureAwait(false);

            if (success)
            {
                await Task.Delay(SettleDelay, timeoutCts.Token).ConfigureAwait(false);
            }

            return new ObservationActionResult
            {
                Success = success,
                Message = success ? successMessage + " Focus returned to winSpark." : failureMessage
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Action timed out — try again with the browser visible."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Browser observation action failed for handle {Handle}", windowHandle);
            return new ObservationActionResult
            {
                Success = false,
                Message = failureMessage
            };
        }
        finally
        {
            await BrowserForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<ObservationActionResult> RunBrowserClickActionAsync(
        long windowHandle,
        string elementLabel,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "No browser window selected."
            };
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ActionTimeout);

        var previousForeground = BrowserForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = BrowserForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);

        var activated = await BrowserForegroundHelper
            .ActivateBrowserAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        if (!activated)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Could not activate browser — restore the window and try again."
            };
        }

        try
        {
            var actionResult = await _automationThreadManager
                .InvokeAsync(() => BrowserWindowAutomation.TryClickPageElement(windowHandle, elementLabel), timeoutCts.Token)
                .ConfigureAwait(false);

            if (actionResult.Success)
                await Task.Delay(SettleDelay, timeoutCts.Token).ConfigureAwait(false);

            return new ObservationActionResult
            {
                Success = actionResult.Success,
                Message = actionResult.Success
                    ? actionResult.Message + " Focus returned to winSpark."
                    : actionResult.Message
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Click timed out — try again with Chrome visible."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Browser click action failed for handle {Handle}", windowHandle);
            return new ObservationActionResult
            {
                Success = false,
                Message = $"Could not click \"{elementLabel}\" in this tab. Run Monitor first, or use a more specific action label."
            };
        }
        finally
        {
            await BrowserForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<ObservationActionResult> RunAppActionAsync(
        long windowHandle,
        Func<bool> action,
        string successMessage,
        string failureMessage,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "No application window selected."
            };
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ActionTimeout);

        var previousForeground = AppWindowForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = AppWindowForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);

        var activated = await AppWindowForegroundHelper
            .ActivateWindowAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        if (!activated)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Could not activate application — restore the window and try again."
            };
        }

        try
        {
            var success = await _automationThreadManager
                .InvokeAsync(action, timeoutCts.Token)
                .ConfigureAwait(false);

            if (success)
            {
                await Task.Delay(SettleDelay, timeoutCts.Token).ConfigureAwait(false);
            }

            return new ObservationActionResult
            {
                Success = success,
                Message = success ? successMessage + " Focus returned to winSpark." : failureMessage
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ObservationActionResult
            {
                Success = false,
                Message = "Action timed out — try again with the app visible."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "App observation action failed for handle {Handle}", windowHandle);
            return new ObservationActionResult
            {
                Success = false,
                Message = failureMessage
            };
        }
        finally
        {
            await AppWindowForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<OutlookMailCaptureResult> RunOutlookCaptureActionAsync(
        long windowHandle,
        CancellationToken cancellationToken)
    {
        if (windowHandle <= 0)
        {
            return new OutlookMailCaptureResult
            {
                Success = false,
                Message = "No Outlook window selected."
            };
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ActionTimeout);

        var previousForeground = AppWindowForegroundHelper.CaptureForegroundHandle();
        var winSparkHandle = AppWindowForegroundHelper.CaptureWinSparkHandle(_discoveryEngine);

        var activated = await AppWindowForegroundHelper
            .ActivateWindowAsync(_windowActions, windowHandle, timeoutCts.Token)
            .ConfigureAwait(false);

        if (!activated)
        {
            return new OutlookMailCaptureResult
            {
                Success = false,
                Message = "Could not activate Outlook — restore the window and try again."
            };
        }

        try
        {
            var context = await _automationThreadManager
                .InvokeAsync(() => AppWindowAutomation.TryCaptureSelectedOutlookMail(windowHandle), timeoutCts.Token)
                .ConfigureAwait(false);

            if (context is null)
            {
                return new OutlookMailCaptureResult
                {
                    Success = false,
                    Message = "Could not read selected mail. Open the mail preview and try again."
                };
            }

            await Task.Delay(SettleDelay, timeoutCts.Token).ConfigureAwait(false);
            return new OutlookMailCaptureResult
            {
                Success = true,
                Message = "Selected mail captured. Focus returned to winSpark.",
                Mail = context
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new OutlookMailCaptureResult
            {
                Success = false,
                Message = "Capture timed out — keep Outlook visible and try again."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Outlook mail capture failed for handle {Handle}", windowHandle);
            return new OutlookMailCaptureResult
            {
                Success = false,
                Message = "Outlook capture failed — try Monitor first, then capture again."
            };
        }
        finally
        {
            await AppWindowForegroundHelper
                .TryRestoreForegroundAsync(_windowActions, winSparkHandle, previousForeground, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
