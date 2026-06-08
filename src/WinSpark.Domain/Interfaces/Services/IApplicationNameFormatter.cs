namespace WinSpark.Domain.Interfaces.Services;

public interface IApplicationNameFormatter
{
    string FormatFriendlyName(string processName, string? windowTitle = null, int processId = 0);
}
