using WinSpark.Domain.Enums;

namespace WinSpark.Domain.Models;

public sealed class TextInjectionRequest
{
    public long WindowHandle { get; init; }
    public ControlLocator Locator { get; init; } = new();
    public string Text { get; init; } = string.Empty;
    public TextInjectionMode Mode { get; init; } = TextInjectionMode.Insert;
    public bool SendEnterAfter { get; init; }
}
