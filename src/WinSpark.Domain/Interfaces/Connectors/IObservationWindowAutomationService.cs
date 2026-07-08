using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

/// <summary>
/// User-initiated actions on observed browser/desktop windows (not WhatsApp).
/// Activates target briefly, performs UIA action, restores winSpark focus.
/// </summary>
public interface IObservationWindowAutomationService
{
    Task<ObservationActionResult> SelectBrowserTabAsync(
        long windowHandle,
        string tabTitle,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> NavigateBrowserAsync(
        long windowHandle,
        string urlOrSearch,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> ExecuteBrowserCommandAsync(
        long windowHandle,
        string userInput,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> ClickBrowserPageElementAsync(
        long windowHandle,
        string elementLabel,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> InvokeBrowserControlAsync(
        long windowHandle,
        string controlLabel,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> InvokeAppControlAsync(
        long windowHandle,
        string controlLabel,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> OpenOutlookLatestUnreadAsync(
        long windowHandle,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> CreateOutlookDraftAsync(
        long windowHandle,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken = default);

    Task<OutlookMailCaptureResult> CaptureOutlookSelectedMailAsync(
        long windowHandle,
        CancellationToken cancellationToken = default);

    Task<ObservationActionResult> SendOutlookDraftAsync(
        long windowHandle,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken = default);
}
