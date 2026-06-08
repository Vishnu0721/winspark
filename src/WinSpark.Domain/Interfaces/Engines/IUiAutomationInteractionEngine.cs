using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IUiAutomationInteractionEngine
{
    Task<UiControlInfo?> FindControlAsync(ControlLocator locator, CancellationToken cancellationToken = default);
    Task<string?> ReadControlValueAsync(ControlLocator locator, CancellationToken cancellationToken = default);
    Task<bool> FocusControlAsync(ControlLocator locator, CancellationToken cancellationToken = default);
    Task<bool> SetControlTextAsync(ControlLocator locator, string text, CancellationToken cancellationToken = default);
    Task<bool> ClickButtonAsync(ControlLocator locator, CancellationToken cancellationToken = default);
    Task<bool> InvokeMenuAsync(ControlLocator locator, CancellationToken cancellationToken = default);
    Task<bool> SelectListItemAsync(ControlLocator locator, string itemName, CancellationToken cancellationToken = default);
    Task<bool> SelectTabAsync(ControlLocator locator, string tabName, CancellationToken cancellationToken = default);
    Task<bool> SendKeyboardInputAsync(long windowHandle, string keys, CancellationToken cancellationToken = default);
    Task<bool> SendMouseClickAsync(long windowHandle, int x, int y, CancellationToken cancellationToken = default);
}
