using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IActionPlanningService
{
    Task<ActionPlan?> CreatePlanAsync(string userIntent, CancellationToken cancellationToken = default);
}
