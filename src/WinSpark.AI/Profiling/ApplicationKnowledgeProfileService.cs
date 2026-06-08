using System.Text.Json;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.Profiling;

public sealed class ApplicationKnowledgeProfileService : IApplicationKnowledgeProfileService
{
    private readonly IAIMemoryRepository _memoryRepository;
    private readonly IApplicationProfileRepository _profileRepository;
    private readonly object _lock = new();

    public ApplicationKnowledgeProfileService(IAIMemoryRepository memoryRepository, IApplicationProfileRepository profileRepository)
    {
        _memoryRepository = memoryRepository;
        _profileRepository = profileRepository;
    }

    public async Task<ApplicationKnowledgeProfile?> GetProfileAsync(string processName, CancellationToken cancellationToken = default)
    {
        var memory = await _memoryRepository.GetByKindAndKeyAsync(AIMemoryKind.Application.ToString(), processName, cancellationToken).ConfigureAwait(false);
        if (memory is not null)
            return JsonSerializer.Deserialize<ApplicationKnowledgeProfile>(memory.ContentJson);

        var entity = await _profileRepository.GetByProcessNameAsync(processName, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        return new ApplicationKnowledgeProfile
        {
            ProcessName = entity.ProcessName,
            FriendlyName = entity.FriendlyName,
            ApplicationPurpose = "Profiled application",
            ObservedPatterns = JsonSerializer.Deserialize<List<string>>(entity.DetectedPatternsJson) ?? [],
            CommonControls = JsonSerializer.Deserialize<List<string>>(entity.DetectedControlsJson) ?? [],
            CommonUserActions = JsonSerializer.Deserialize<List<string>>(entity.SupportedActionsJson) ?? [],
            UpdatedAtUtc = entity.UpdatedAtUtc
        };
    }

    public async Task<ApplicationKnowledgeProfile> UpdateFromEventAsync(string processName, string eventType, string? windowTitle = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            // serialize updates per process
        }

        var existing = await GetProfileAsync(processName, cancellationToken).ConfigureAwait(false)
            ?? new ApplicationKnowledgeProfile { ProcessName = processName, FriendlyName = processName };

        var patterns = existing.ObservedPatterns.ToList();
        var pattern = $"{eventType}:{windowTitle ?? "*"}";
        if (!patterns.Contains(pattern, StringComparer.OrdinalIgnoreCase))
            patterns.Add(pattern);

        var actions = existing.CommonUserActions.ToList();
        if (eventType.Contains("Activated", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(windowTitle))
        {
            var action = $"Activate: {windowTitle}";
            if (!actions.Contains(action, StringComparer.OrdinalIgnoreCase))
                actions.Add(action);
        }

        var stats = existing.UsageStatistics;
        var hourly = new Dictionary<string, int>(stats.HourlyUsage);
        var hourKey = DateTime.UtcNow.ToString("HH");
        hourly[hourKey] = hourly.GetValueOrDefault(hourKey) + 1;

        var history = existing.BehaviorHistory.ToList();
        history.Add(new BehaviorHistoryEntry
        {
            Action = eventType,
            Context = windowTitle ?? string.Empty,
            OccurredAtUtc = DateTime.UtcNow
        });
        if (history.Count > 100)
            history = history.TakeLast(100).ToList();

        var updated = new ApplicationKnowledgeProfile
        {
            ProcessName = processName,
            FriendlyName = existing.FriendlyName,
            ApplicationPurpose = InferPurpose(processName),
            ObservedPatterns = patterns.TakeLast(50).ToList(),
            CommonControls = existing.CommonControls,
            CommonUserActions = actions.TakeLast(30).ToList(),
            UsageStatistics = new ApplicationUsageStatistics
            {
                TotalWindowOpens = stats.TotalWindowOpens + (eventType.Contains("Opened", StringComparison.OrdinalIgnoreCase) ? 1 : 0),
                TotalActivations = stats.TotalActivations + (eventType.Contains("Activated", StringComparison.OrdinalIgnoreCase) ? 1 : 0),
                TotalNotifications = stats.TotalNotifications,
                TotalActiveTime = stats.TotalActiveTime,
                HourlyUsage = hourly
            },
            BehaviorHistory = history,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await _memoryRepository.UpsertAsync(new Domain.Entities.AIMemoryEntity
        {
            MemoryKind = AIMemoryKind.Application.ToString(),
            Key = processName,
            ContentJson = JsonSerializer.Serialize(updated),
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);

        return updated;
    }

    public async Task<IReadOnlyList<ApplicationKnowledgeProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default)
    {
        var memories = await _memoryRepository.GetByKindAsync(AIMemoryKind.Application.ToString(), 100, cancellationToken).ConfigureAwait(false);
        return memories
            .Select(m => JsonSerializer.Deserialize<ApplicationKnowledgeProfile>(m.ContentJson))
            .Where(p => p is not null)
            .Cast<ApplicationKnowledgeProfile>()
            .ToList();
    }

    private static string InferPurpose(string processName) => processName.ToLowerInvariant() switch
    {
        var p when p.Contains("chrome") || p.Contains("msedge") || p.Contains("firefox") => "Web browser",
        var p when p.Contains("excel") => "Spreadsheet",
        var p when p.Contains("explorer") => "File management",
        var p when p.Contains("notepad") => "Text editing",
        var p when p.Contains("calc") => "Calculator",
        _ => "Desktop application"
    };
}
