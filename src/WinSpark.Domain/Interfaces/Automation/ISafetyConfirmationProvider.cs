namespace WinSpark.Domain.Interfaces.Automation;

public interface ISafetyConfirmationProvider
{
    Task<bool> ConfirmDangerousActionAsync(string actionName, string targetDescription, CancellationToken cancellationToken = default);
}
