using System.Text.Json;
using System.Windows.Automation;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services;

public sealed class ConnectorDiagnosticsService : IConnectorDiagnosticsService
{
    private const int MaxDepth = 6;
    private const int MaxChildren = 40;

    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IAutomationThreadManager _staManager;

    public ConnectorDiagnosticsService(
        IApplicationConnectorRegistry connectorRegistry,
        IWindowDiscoveryEngine discoveryEngine,
        IAutomationThreadManager staManager)
    {
        _connectorRegistry = connectorRegistry;
        _discoveryEngine = discoveryEngine;
        _staManager = staManager;
    }

    public async Task<ConnectorDiagnosticNode?> CaptureTreeAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var handle = ResolveWindowHandle(connectorId);
        if (handle == 0)
            return null;

        return await _staManager.InvokeAsync(() => BuildTree(handle), cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HighlightControlAsync(string connectorId, UiControlSelector selector, CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var handle = selector.Process.Length > 0
            ? _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains(selector.Process, StringComparison.OrdinalIgnoreCase))?.Handle ?? 0
            : ResolveWindowHandle(connectorId);

        if (handle == 0)
            return false;

        return await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(handle));
            if (root is null)
                return false;

            var target = FindBySelector(root, selector);
            if (target is null)
                return false;

            try
            {
                target.SetFocus();
                return true;
            }
            catch
            {
                return false;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private long ResolveWindowHandle(string connectorId)
    {
        var connector = _connectorRegistry.GetConnector(connectorId);
        if (connector is null)
            return 0;

        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return 0;

        return connector.Platform.ToLowerInvariant() switch
        {
            "whatsapp" => snapshot.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))?.Handle ?? 0,
            "outlook" => snapshot.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains("outlook", StringComparison.OrdinalIgnoreCase))?.Handle ?? 0,
            "browser" => snapshot.Windows.FirstOrDefault(w =>
                w.ProcessName.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                w.ProcessName.Contains("msedge", StringComparison.OrdinalIgnoreCase))?.Handle ?? 0,
            _ => snapshot.Windows.FirstOrDefault()?.Handle ?? 0
        };
    }

    private static ConnectorDiagnosticNode BuildTree(long windowHandle)
    {
        var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
        if (root is null)
        {
            return new ConnectorDiagnosticNode
            {
                Name = "Unavailable",
                ControlType = "None",
                WindowTitle = string.Empty
            };
        }

        return MapNode(root, SafeGet(() => root.Current.Name) ?? string.Empty, 0);
    }

    private static ConnectorDiagnosticNode MapNode(AutomationElement element, string windowTitle, int depth)
    {
        var name = SafeGet(() => element.Current.Name) ?? string.Empty;
        var controlType = SafeGet(() => element.Current.ControlType.ProgrammaticName) ?? string.Empty;
        var automationId = SafeGet(() => element.Current.AutomationId) ?? string.Empty;
        var bounds = SafeGet(() => element.Current.BoundingRectangle.ToString()) ?? string.Empty;
        var patterns = GetSupportedPatterns(element);

        var selector = new UiControlSelector
        {
            Process = string.Empty,
            ControlType = controlType.Replace("ControlType.", string.Empty),
            Name = name,
            AutomationId = automationId
        };

        var children = new List<ConnectorDiagnosticNode>();
        if (depth < MaxDepth)
        {
            AutomationElementCollection? childCollection = null;
            try { childCollection = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { /* ignore */ }

            if (childCollection is not null)
            {
                var count = Math.Min(childCollection.Count, MaxChildren);
                for (var i = 0; i < count; i++)
                    children.Add(MapNode(childCollection[i], windowTitle, depth + 1));
            }
        }

        return new ConnectorDiagnosticNode
        {
            Name = name,
            ControlType = controlType,
            AutomationId = automationId,
            BoundingRectangle = bounds,
            SupportedPatterns = patterns,
            WindowTitle = windowTitle,
            SelectorJson = JsonSerializer.Serialize(selector),
            Children = children
        };
    }

    private static AutomationElement? FindBySelector(AutomationElement root, UiControlSelector selector)
    {
        var queue = new Queue<AutomationElement>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var element = queue.Dequeue();
            var name = SafeGet(() => element.Current.Name) ?? string.Empty;
            var automationId = SafeGet(() => element.Current.AutomationId) ?? string.Empty;
            var controlType = SafeGet(() => element.Current.ControlType.ProgrammaticName) ?? string.Empty;

            var typeMatch = string.IsNullOrWhiteSpace(selector.ControlType) ||
                            controlType.Contains(selector.ControlType, StringComparison.OrdinalIgnoreCase);
            var nameMatch = string.IsNullOrWhiteSpace(selector.Name) ||
                            name.Equals(selector.Name, StringComparison.OrdinalIgnoreCase);
            var idMatch = string.IsNullOrWhiteSpace(selector.AutomationId) ||
                          automationId.Equals(selector.AutomationId, StringComparison.OrdinalIgnoreCase);

            if (typeMatch && nameMatch && idMatch)
                return element;

            AutomationElementCollection? children = null;
            try { children = element.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { continue; }

            if (children is null)
                continue;

            foreach (AutomationElement child in children)
                queue.Enqueue(child);
        }

        return null;
    }

    private static string GetSupportedPatterns(AutomationElement element)
    {
        var patterns = new List<string>();
        foreach (var pattern in new[] { ValuePattern.Pattern, InvokePattern.Pattern, TextPattern.Pattern })
        {
            try
            {
                if (element.TryGetCurrentPattern(pattern, out _))
                    patterns.Add(pattern.ProgrammaticName);
            }
            catch { /* ignore */ }
        }

        return string.Join(", ", patterns);
    }

    private static string? SafeGet(Func<string?> getter)
    {
        try { return getter(); }
        catch { return null; }
    }
}
