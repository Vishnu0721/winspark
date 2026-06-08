using System.Windows;
using WinSpark.Domain.Interfaces.Automation;

namespace WinSpark.App.Services;

public sealed class WpfSafetyConfirmationProvider : ISafetyConfirmationProvider
{
    public Task<bool> ConfirmDangerousActionAsync(string actionName, string targetDescription, CancellationToken cancellationToken = default)
    {
        return Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var result = MessageBox.Show(
                $"winSpark is about to execute a dangerous automation action.\n\nAction: {actionName}\nTarget: {targetDescription}\n\nAllow this action?",
                "Automation Safety Confirmation",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            return result == MessageBoxResult.Yes;
        }).Task;
    }
}
