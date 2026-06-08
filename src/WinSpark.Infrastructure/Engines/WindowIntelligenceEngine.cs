using System.Diagnostics;
using System.Windows.Automation;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Domain.Models;

namespace WinSpark.Infrastructure.Engines;

public sealed class WindowIntelligenceEngine : IWindowIntelligenceEngine
{
    private readonly IAutomationThreadManager _staManager;
    private readonly IPluginRegistry _pluginRegistry;
    private readonly ILogger<WindowIntelligenceEngine> _logger;
    private int _controlCount;

    public WindowIntelligenceEngine(
        IAutomationThreadManager staManager,
        IPluginRegistry pluginRegistry,
        ILogger<WindowIntelligenceEngine> logger)
    {
        _staManager = staManager;
        _pluginRegistry = pluginRegistry;
        _logger = logger;
    }

    public async Task<WindowIntelligenceResult> AnalyzeWindowAsync(WindowInfo window, CancellationToken cancellationToken = default)
    {
        foreach (var analyzer in _pluginRegistry.WindowAnalyzers)
        {
            if (!analyzer.CanAnalyze(window))
                continue;

            var pluginResult = await analyzer.AnalyzeAsync(window, cancellationToken).ConfigureAwait(false);
            if (pluginResult.IsSuccess)
                return pluginResult;
        }

        return await AnalyzeWindowByHandleAsync(window.Handle, cancellationToken).ConfigureAwait(false);
    }

    public Task<WindowIntelligenceResult> AnalyzeWindowByHandleAsync(long windowHandle, CancellationToken cancellationToken = default)
        => _staManager.InvokeAsync(() => AnalyzeInternal(new IntPtr(windowHandle), cancellationToken), cancellationToken);

    private WindowIntelligenceResult AnalyzeInternal(IntPtr windowHandle, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        _controlCount = 0;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var element = AutomationElement.FromHandle(windowHandle);
            if (element is null)
            {
                return CreateErrorResult(windowHandle, stopwatch, "Unable to obtain UI Automation element for window.");
            }

            var root = BuildControlTree(element, 0, cancellationToken);
            stopwatch.Stop();

            var processId = 0;
            var processName = string.Empty;
            try
            {
                processId = element.Current.ProcessId;
                using var process = Process.GetProcessById(processId);
                processName = process.ProcessName;
            }
            catch
            {
                // Non-critical metadata.
            }

            _logger.LogDebug(
                "Analyzed window {Handle} with {ControlCount} controls in {ElapsedMs}ms",
                windowHandle.ToInt64(),
                _controlCount,
                stopwatch.Elapsed.TotalMilliseconds);

            return new WindowIntelligenceResult
            {
                WindowHandle = windowHandle.ToInt64(),
                WindowTitle = element.Current.Name ?? string.Empty,
                ProcessName = processName,
                ProcessId = processId,
                AnalyzedAtUtc = DateTime.UtcNow,
                AnalysisDuration = stopwatch.Elapsed,
                RootControl = root
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Window intelligence analysis failed for handle {Handle}", windowHandle.ToInt64());
            return CreateErrorResult(windowHandle, stopwatch, ex.Message);
        }
    }

    private UiControlInfo? BuildControlTree(AutomationElement element, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (depth > WinSparkConstants.MaxControlTreeDepth || _controlCount >= WinSparkConstants.MaxControlsPerWindow)
            return null;

        _controlCount++;

        var children = new List<UiControlInfo>();
        if (depth < WinSparkConstants.MaxControlTreeDepth && _controlCount < WinSparkConstants.MaxControlsPerWindow)
        {
            try
            {
                var childCollection = element.FindAll(TreeScope.Children, Condition.TrueCondition);
                foreach (AutomationElement child in childCollection)
                {
                    if (_controlCount >= WinSparkConstants.MaxControlsPerWindow)
                        break;

                    var childInfo = BuildControlTree(child, depth + 1, cancellationToken);
                    if (childInfo is not null)
                        children.Add(childInfo);
                }
            }
            catch
            {
                // Some controls deny child enumeration.
            }
        }

        return new UiControlInfo
        {
            Name = SafeGet(() => element.Current.Name) ?? string.Empty,
            AutomationId = SafeGet(() => element.Current.AutomationId) ?? string.Empty,
            ClassName = SafeGet(() => element.Current.ClassName) ?? string.Empty,
            ControlType = MapControlType(element.Current.ControlType),
            Value = TryGetValue(element),
            HelpText = SafeGet(() => element.Current.HelpText),
            IsEnabled = SafeGetBool(() => element.Current.IsEnabled),
            IsOffscreen = SafeGetBool(() => element.Current.IsOffscreen),
            Children = children
        };
    }

    private static string? TryGetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valuePatternObj) &&
                valuePatternObj is ValuePattern valuePattern)
            {
                return valuePattern.Current.Value;
            }
        }
        catch
        {
            // Pattern not supported.
        }

        return null;
    }

    private static T? SafeGet<T>(Func<T> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return default;
        }
    }

    private static bool SafeGetBool(Func<bool> getter)
    {
        try { return getter(); } catch { return false; }
    }

    private static ControlTypeKind MapControlType(ControlType controlType)
    {
        if (controlType == ControlType.Button) return ControlTypeKind.Button;
        if (controlType == ControlType.Edit) return ControlTypeKind.TextBox;
        if (controlType == ControlType.Text) return ControlTypeKind.Label;
        if (controlType == ControlType.List) return ControlTypeKind.List;
        if (controlType == ControlType.Menu) return ControlTypeKind.Menu;
        if (controlType == ControlType.MenuItem) return ControlTypeKind.MenuItem;
        if (controlType == ControlType.ComboBox) return ControlTypeKind.ComboBox;
        if (controlType == ControlType.CheckBox) return ControlTypeKind.CheckBox;
        if (controlType == ControlType.RadioButton) return ControlTypeKind.RadioButton;
        if (controlType == ControlType.Tree) return ControlTypeKind.Tree;
        if (controlType == ControlType.DataGrid) return ControlTypeKind.DataGrid;
        if (controlType == ControlType.Tab) return ControlTypeKind.Tab;
        if (controlType == ControlType.Window) return ControlTypeKind.Window;
        if (controlType == ControlType.Pane) return ControlTypeKind.Pane;
        if (controlType == ControlType.Document) return ControlTypeKind.Document;

        return ControlTypeKind.Other;
    }

    private WindowIntelligenceResult CreateErrorResult(IntPtr handle, Stopwatch stopwatch, string message)
    {
        stopwatch.Stop();
        return new WindowIntelligenceResult
        {
            WindowHandle = handle.ToInt64(),
            AnalyzedAtUtc = DateTime.UtcNow,
            AnalysisDuration = stopwatch.Elapsed,
            ErrorMessage = message
        };
    }
}
