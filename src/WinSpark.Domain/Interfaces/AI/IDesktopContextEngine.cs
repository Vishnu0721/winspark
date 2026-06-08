using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.Domain.Interfaces.AI;

public interface IDesktopContextEngine : IContextAnalyzer
{
    Task<DesktopContext> BuildCurrentContextAsync(CancellationToken cancellationToken = default);
    Task<string> SaveSnapshotAsync(DesktopContext context, CancellationToken cancellationToken = default);
}
