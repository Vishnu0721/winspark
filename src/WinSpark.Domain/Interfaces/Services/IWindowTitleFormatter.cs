namespace WinSpark.Domain.Interfaces.Services;

public interface IWindowTitleFormatter
{
    string FormatDisplayTitle(string? windowTitle, string friendlyAppName);

    string FormatWindowListLabel(string friendlyAppName, string? windowTitle);
}
