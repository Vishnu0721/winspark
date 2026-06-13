using Microsoft.Extensions.Logging;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private async Task RunBackgroundIntelRefreshSafeAsync()
    {
        try
        {
            await RefreshApplicationIntelligenceDebouncedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Background application intelligence refresh failed");
        }
    }

    private async Task RunSafeAsync(Func<Task> action, Action<string> setStatus, string operationName)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Operation} failed", operationName);
            await _dispatcher.InvokeAsync(() =>
                setStatus($"{operationName} failed: {ex.Message}"));
        }
    }
}
