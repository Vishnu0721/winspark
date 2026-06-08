using WinSpark.Domain.Models;

namespace WinSpark.Domain.Interfaces.Engines;

public interface IApplicationProfilingService
{
    Task<ApplicationProfile> BuildProfileAsync(string processName, IReadOnlyList<WindowInfo> windows, CancellationToken cancellationToken = default);
    Task<ApplicationProfile?> GetProfileAsync(string processName, CancellationToken cancellationToken = default);
    Task SaveProfileAsync(ApplicationProfile profile, CancellationToken cancellationToken = default);
}
