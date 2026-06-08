using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.Engines;

public sealed class TextInjectionEngine : ITextInjectionEngine
{
    private readonly IUiAutomationInteractionEngine _uiAutomation;

    public TextInjectionEngine(IUiAutomationInteractionEngine uiAutomation)
    {
        _uiAutomation = uiAutomation;
    }

    public async Task<UiControlInfo?> FindInputControlAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default)
    {
        locator = locator with { WindowHandle = windowHandle };
        return await _uiAutomation.FindControlAsync(locator, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TextInjectionResult> InjectTextAsync(TextInjectionRequest request, CancellationToken cancellationToken = default)
    {
        return request.Mode switch
        {
            TextInjectionMode.Insert => await InsertTextAsync(request.WindowHandle, request.Locator, request.Text, cancellationToken).ConfigureAwait(false),
            TextInjectionMode.Append => await AppendTextAsync(request.WindowHandle, request.Locator, request.Text, cancellationToken).ConfigureAwait(false),
            TextInjectionMode.Replace => await ReplaceTextAsync(request.WindowHandle, request.Locator, request.Text, cancellationToken).ConfigureAwait(false),
            TextInjectionMode.Clear => await ClearTextAsync(request.WindowHandle, request.Locator, cancellationToken).ConfigureAwait(false),
            _ => TextInjectionResult.Failed("Unsupported injection mode.")
        };
    }

    public async Task<TextInjectionResult> InsertTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default)
    {
        var current = await _uiAutomation.ReadControlValueAsync(locator with { WindowHandle = windowHandle }, cancellationToken).ConfigureAwait(false);
        var combined = (current ?? string.Empty) + text;
        return await ApplyTextAsync(windowHandle, locator, combined, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TextInjectionResult> AppendTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default)
        => await InsertTextAsync(windowHandle, locator, text, cancellationToken).ConfigureAwait(false);

    public async Task<TextInjectionResult> ReplaceTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken = default)
        => await ApplyTextAsync(windowHandle, locator, text, cancellationToken).ConfigureAwait(false);

    public async Task<TextInjectionResult> ClearTextAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default)
        => await ApplyTextAsync(windowHandle, locator, string.Empty, cancellationToken).ConfigureAwait(false);

    public async Task<bool> SendEnterKeyAsync(long windowHandle, ControlLocator locator, CancellationToken cancellationToken = default)
    {
        await _uiAutomation.FocusControlAsync(locator with { WindowHandle = windowHandle }, cancellationToken).ConfigureAwait(false);
        return await _uiAutomation.SendKeyboardInputAsync(windowHandle, "\r", cancellationToken).ConfigureAwait(false);
    }

    private async Task<TextInjectionResult> ApplyTextAsync(long windowHandle, ControlLocator locator, string text, CancellationToken cancellationToken)
    {
        locator = locator with { WindowHandle = windowHandle };

        if (!await _uiAutomation.FocusControlAsync(locator, cancellationToken).ConfigureAwait(false))
            return TextInjectionResult.Failed("Unable to focus target control.");

        if (!await _uiAutomation.SetControlTextAsync(locator, text, cancellationToken).ConfigureAwait(false))
            return TextInjectionResult.Failed("Unable to set control text via UI Automation.");

        return TextInjectionResult.Succeeded(text);
    }
}
