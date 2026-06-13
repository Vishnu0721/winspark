using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models;
using WinSpark.Domain.Utilities;

namespace WinSpark.Infrastructure.Engines;

public sealed class ApplicationProfilingService : IApplicationProfilingService
{
    private readonly IWindowIntelligenceEngine _intelligenceEngine;
    private readonly IAutomationComponentRegistry _componentRegistry;
    private readonly IApplicationProfileRepository _profileRepository;
    private readonly ILogger<ApplicationProfilingService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public ApplicationProfilingService(
        IWindowIntelligenceEngine intelligenceEngine,
        IAutomationComponentRegistry componentRegistry,
        IApplicationProfileRepository profileRepository,
        ILogger<ApplicationProfilingService> logger)
    {
        _intelligenceEngine = intelligenceEngine;
        _componentRegistry = componentRegistry;
        _profileRepository = profileRepository;
        _logger = logger;
    }

    public async Task<ApplicationProfile> BuildProfileAsync(string processName, IReadOnlyList<WindowInfo> windows, CancellationToken cancellationToken = default)
    {
        var first = windows.FirstOrDefault();
        var controlSummaries = new Dictionary<ControlTypeKind, (int Count, List<string> Names)>();
        var patterns = new List<string>();

        foreach (var window in windows.Take(3))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _intelligenceEngine.AnalyzeWindowAsync(window, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess || result.RootControl is null)
                continue;

            AggregateControls(result.RootControl, controlSummaries);
        }

        if (controlSummaries.ContainsKey(ControlTypeKind.TextBox))
            patterns.Add("Text input detected — suitable for Text Injection Engine");
        if (controlSummaries.ContainsKey(ControlTypeKind.Button))
            patterns.Add("Interactive buttons detected — suitable for UI Automation click");
        if (controlSummaries.ContainsKey(ControlTypeKind.Menu))
            patterns.Add("Menu structure detected — suitable for menu invocation");
        if (controlSummaries.ContainsKey(ControlTypeKind.List) || controlSummaries.ContainsKey(ControlTypeKind.Tree))
            patterns.Add("List/Tree controls detected — suitable for item selection");

        var supportedActions = _componentRegistry.GetActionDescriptors().Select(a => a.DisplayName).ToList();
        var capabilities = new List<string>
        {
            "Window Actions (bring to front, minimize, maximize, close)",
            "UI Automation read and interact",
            "Text Injection (insert, append, replace, clear)",
            "Automation Rules"
        };

        if (processName.Contains("whatsapp", StringComparison.OrdinalIgnoreCase))
            capabilities.Add("Future: WhatsApp plugin messaging automation");
        if (processName.Contains("teams", StringComparison.OrdinalIgnoreCase))
            capabilities.Add("Future: Teams plugin chat automation");
        if (processName.Contains("outlook", StringComparison.OrdinalIgnoreCase))
            capabilities.Add("Future: Outlook plugin email automation");

        var profile = new ApplicationProfile
        {
            ProcessName = processName,
            FriendlyName = first?.FriendlyName ?? processName,
            ExecutablePath = first?.ExecutablePath ?? string.Empty,
            ProcessInformation = new Dictionary<string, string>
            {
                ["ProcessName"] = processName,
                ["WindowCount"] = windows.Count.ToString(),
                ["ExecutablePath"] = first?.ExecutablePath ?? string.Empty
            },
            DetectedControls = controlSummaries.Select(kv => new ControlPatternSummary
            {
                ControlType = kv.Key.ToString(),
                Count = kv.Value.Count,
                SampleNames = kv.Value.Names.Take(5).ToList()
            }).ToList(),
            DetectedPatterns = patterns,
            SupportedActions = supportedActions,
            AutomationCapabilities = capabilities,
            ProfiledAtUtc = DateTime.UtcNow
        };

        await SaveProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Built application profile for {ProcessName}", processName);
        return profile;
    }

    public async Task<ApplicationProfile?> GetProfileAsync(string processName, CancellationToken cancellationToken = default)
    {
        var entity = await _profileRepository.GetByProcessNameAsync(processName, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : MapFromEntity(entity);
    }

    public async Task SaveProfileAsync(ApplicationProfile profile, CancellationToken cancellationToken = default)
    {
        await _profileRepository.UpsertAsync(new ApplicationProfileEntity
        {
            ProcessName = profile.ProcessName,
            FriendlyName = profile.FriendlyName,
            ExecutablePath = profile.ExecutablePath,
            ProcessInformationJson = JsonSerializer.Serialize(profile.ProcessInformation, JsonOptions),
            DetectedControlsJson = JsonSerializer.Serialize(profile.DetectedControls, JsonOptions),
            DetectedPatternsJson = JsonSerializer.Serialize(profile.DetectedPatterns, JsonOptions),
            SupportedActionsJson = JsonSerializer.Serialize(profile.SupportedActions, JsonOptions),
            AutomationCapabilitiesJson = JsonSerializer.Serialize(profile.AutomationCapabilities, JsonOptions),
            ProfiledAtUtc = profile.ProfiledAtUtc,
            UpdatedAtUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    private static void AggregateControls(UiControlInfo control, Dictionary<ControlTypeKind, (int Count, List<string> Names)> summaries)
    {
        if (control.ControlType != ControlTypeKind.Unknown && control.ControlType != ControlTypeKind.Other)
        {
            if (!summaries.TryGetValue(control.ControlType, out var entry))
                entry = (0, new List<string>());

            entry.Count++;
            if (!string.IsNullOrWhiteSpace(control.Name) && entry.Names.Count < 10)
                entry.Names.Add(control.Name);

            summaries[control.ControlType] = entry;
        }

        foreach (var child in control.Children)
            AggregateControls(child, summaries);
    }

    private static ApplicationProfile MapFromEntity(ApplicationProfileEntity entity) => new()
    {
        ProcessName = entity.ProcessName,
        FriendlyName = entity.FriendlyName,
        ExecutablePath = entity.ExecutablePath,
        ProcessInformation = Deserialize<Dictionary<string, string>>(entity.ProcessInformationJson) ?? new(),
        DetectedControls = Deserialize<List<ControlPatternSummary>>(entity.DetectedControlsJson) ?? [],
        DetectedPatterns = JsonStringListParser.Parse(entity.DetectedPatternsJson),
        SupportedActions = JsonStringListParser.Parse(entity.SupportedActionsJson),
        AutomationCapabilities = JsonStringListParser.Parse(entity.AutomationCapabilitiesJson),
        ProfiledAtUtc = entity.ProfiledAtUtc
    };

    private static T? Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        return JsonSerializer.Deserialize<T>(json, JsonOptions);
    }
}
