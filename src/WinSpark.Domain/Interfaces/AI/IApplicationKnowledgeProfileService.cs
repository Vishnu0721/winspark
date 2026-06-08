using WinSpark.Domain.Models.AI;

namespace WinSpark.Domain.Interfaces.AI;

public interface IApplicationKnowledgeProfileService
{
    Task<ApplicationKnowledgeProfile?> GetProfileAsync(string processName, CancellationToken cancellationToken = default);
    Task<ApplicationKnowledgeProfile> UpdateFromEventAsync(string processName, string eventType, string? windowTitle = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApplicationKnowledgeProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default);
}
