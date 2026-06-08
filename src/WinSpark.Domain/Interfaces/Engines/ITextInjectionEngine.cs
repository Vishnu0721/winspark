using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface ITextInjectionEngine
{
    Task<UiControlInfo?> FindInputControlAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default);
    Task<TextInjectionResult> InjectTextAsync(TextInjectionRequest request, CancellationToken cancellationToken = default);
    Task<TextInjectionResult> InsertTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default);
    Task<TextInjectionResult> AppendTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default);
    Task<TextInjectionResult> ReplaceTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default);
    Task<TextInjectionResult> ClearTextAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default);
    Task<bool> SendEnterKeyAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default);
}
