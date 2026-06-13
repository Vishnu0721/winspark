using System.Text.Json;
using System.Windows.Automation;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Infrastructure.Services;

public sealed class UiSelectorEngine : IUiSelectorEngine
{
    private readonly IConnectorSelectorRepository _selectorRepository;
    private readonly IUnifiedSelectorRepository _unifiedSelectorRepository;
    private readonly IAutomationThreadManager _staManager;

    public UiSelectorEngine(
        IConnectorSelectorRepository selectorRepository,
        IUnifiedSelectorRepository unifiedSelectorRepository,
        IAutomationThreadManager staManager)
    {
        _selectorRepository = selectorRepository;
        _unifiedSelectorRepository = unifiedSelectorRepository;
        _staManager = staManager;
    }

    public UiControlSelector BuildSelector(string process, string controlType, string name, string automationId, string className = "") =>
        new()
        {
            Process = process,
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            ClassName = className,
            Confidence = CalculateConfidence(new UiControlSelector
            {
                Process = process,
                ControlType = controlType,
                Name = name,
                AutomationId = automationId,
                ClassName = className
            }, found: false)
        };

    public async Task<SelectorTestResult> TestSelectorAsync(UiControlSelector selector, long windowHandle, CancellationToken cancellationToken = default)
    {
        if (windowHandle == 0)
            return new SelectorTestResult { Found = false, Message = "No target window handle." };

        return await _staManager.InvokeAsync(() =>
        {
            var root = AutomationElement.FromHandle(new IntPtr(windowHandle));
            if (root is null)
                return new SelectorTestResult { Found = false, Message = "Window automation root not found." };

            var match = FindMatch(root, selector);
            if (match is null)
            {
                return new SelectorTestResult
                {
                    Found = false,
                    Confidence = CalculateConfidence(selector, false),
                    Message = "Selector did not match any control."
                };
            }

            return new SelectorTestResult
            {
                Found = true,
                Confidence = CalculateConfidence(selector, true),
                Message = "Selector matched control.",
                MatchedName = SafeGet(() => match.Current.Name),
                MatchedAutomationId = SafeGet(() => match.Current.AutomationId)
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UiControlSelector> SaveSelectorAsync(UiControlSelector selector, CancellationToken cancellationToken = default)
    {
        await _unifiedSelectorRepository.EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        await _unifiedSelectorRepository.UpsertAsync(new UnifiedSelectorRecord
        {
            SelectorId = string.IsNullOrWhiteSpace(selector.SelectorId) ? Guid.NewGuid().ToString("N") : selector.SelectorId,
            ConnectorId = selector.ConnectorId,
            ProcessName = selector.Process,
            Purpose = string.Empty,
            SelectorJson = JsonSerializer.Serialize(selector),
            Confidence = selector.Confidence,
            LastValidatedUtc = selector.LastValidatedUtc ?? DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
        return selector;
    }

    public async Task<SelectorTestResult> RevalidateSelectorAsync(string selectorId, long windowHandle, CancellationToken cancellationToken = default)
    {
        var entity = await _selectorRepository.GetBySelectorIdAsync(selectorId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return new SelectorTestResult { Found = false, Message = "Selector not found." };

        var selector = JsonSerializer.Deserialize<UiControlSelector>(entity.SelectorJson) ?? new UiControlSelector();
        var result = await TestSelectorAsync(selector, windowHandle, cancellationToken).ConfigureAwait(false);

        selector.Confidence = result.Confidence;
        selector.LastValidatedUtc = DateTime.UtcNow;
        await SaveSelectorAsync(selector, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<IReadOnlyList<UiControlSelector>> GetSelectorsAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        await _unifiedSelectorRepository.EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var records = await _unifiedSelectorRepository.GetOrderedAsync(connectorId, cancellationToken: cancellationToken).ConfigureAwait(false);
        return records.Select(r => r.ToUiSelector()).ToList();
    }

    public double CalculateConfidence(UiControlSelector selector, bool found)
    {
        if (!found)
            return 0.2;

        var score = 0.4;
        if (!string.IsNullOrWhiteSpace(selector.AutomationId)) score += 0.35;
        if (!string.IsNullOrWhiteSpace(selector.Name)) score += 0.15;
        if (!string.IsNullOrWhiteSpace(selector.ControlType)) score += 0.1;
        return Math.Min(1.0, score);
    }

    private static AutomationElement? FindMatch(AutomationElement root, UiControlSelector selector)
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

    private static string? SafeGet(Func<string?> getter)
    {
        try { return getter(); }
        catch { return null; }
    }
}
