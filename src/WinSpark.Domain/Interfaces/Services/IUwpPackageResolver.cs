namespace WinSpark.Domain.Interfaces.Services;

/// <summary>
/// Resolves friendly display names for UWP / packaged applications hosted in shell processes.
/// </summary>
public interface IUwpPackageResolver
{
    bool IsUwpHostProcess(string processName);

    string? ResolveDisplayName(string processName, string? windowTitle, int processId = 0);
}
