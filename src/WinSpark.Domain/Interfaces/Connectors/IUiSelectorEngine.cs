using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IUiSelectorEngine
{
    UiControlSelector BuildSelector(string process, string controlType, string name, string automationId, string className = "");
    Task<SelectorTestResult> TestSelectorAsync(UiControlSelector selector, long windowHandle, CancellationToken cancellationToken = default);
    Task<UiControlSelector> SaveSelectorAsync(UiControlSelector selector, CancellationToken cancellationToken = default);
    Task<SelectorTestResult> RevalidateSelectorAsync(string selectorId, long windowHandle, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UiControlSelector>> GetSelectorsAsync(string connectorId, CancellationToken cancellationToken = default);
    double CalculateConfidence(UiControlSelector selector, bool found);
}
