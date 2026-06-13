using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.Connectors;

public interface IManualValidationService
{
    Task<ManualValidationComparison> SubmitChecklistAsync(
        ManualValidationChecklist operatorChecklist,
        string? runId = null,
        CancellationToken cancellationToken = default);

    Task<ManualValidationComparison?> GetLatestAsync(CancellationToken cancellationToken = default);
}
