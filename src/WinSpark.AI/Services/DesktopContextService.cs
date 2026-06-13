using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Providers;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;

namespace WinSpark.AI.Services;

public sealed class DesktopContextService : IDesktopContextService
{
    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IEventMonitoringEngine _eventEngine;
    private readonly IApplicationAgentManager _agentManager;
    private readonly ICommunicationAgentManager _communicationManager;
    private readonly IDesktopContextEngine _contextEngine;
    private readonly IAIGateway _gateway;
    private readonly IAISafetyService _safetyService;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly ILogger<DesktopContextService> _logger;

    public DesktopContextService(
        IWindowDiscoveryEngine discoveryEngine,
        IEventMonitoringEngine eventEngine,
        IApplicationAgentManager agentManager,
        ICommunicationAgentManager communicationManager,
        IDesktopContextEngine contextEngine,
        IAIGateway gateway,
        IAISafetyService safetyService,
        ISettingsRepository settingsRepository,
        IApplicationConnectorRegistry connectorRegistry,
        ILogger<DesktopContextService> logger)
    {
        _discoveryEngine = discoveryEngine;
        _eventEngine = eventEngine;
        _agentManager = agentManager;
        _communicationManager = communicationManager;
        _contextEngine = contextEngine;
        _gateway = gateway;
        _safetyService = safetyService;
        _settingsRepository = settingsRepository;
        _connectorRegistry = connectorRegistry;
        _logger = logger;
    }

    public Task<ApplicationIntelligence> AnalyzeActiveApplicationAsync(CancellationToken cancellationToken = default)
    {
        var active = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w => w.IsActive);
        if (active is null)
        {
            return Task.FromResult(new ApplicationIntelligence
            {
                Summary = "No active window detected."
            });
        }

        return AnalyzeApplicationAsync(active.ProcessName, active.Title, cancellationToken);
    }

    public async Task<ApplicationIntelligence> AnalyzeApplicationAsync(string processName, string? windowTitle = null, CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot ?? await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        var window = snapshot.Windows.FirstOrDefault(w =>
            w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrEmpty(windowTitle) || w.Title.Equals(windowTitle, StringComparison.OrdinalIgnoreCase)))
            ?? snapshot.Windows.FirstOrDefault(w => w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));

        var title = window?.Title ?? windowTitle ?? processName;
        var friendly = window?.FriendlyName ?? processName;
        var events = await _eventEngine.GetRecentEventsAsync(15, cancellationToken).ConfigureAwait(false);
        var recentForApp = events.Where(e => e.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase)).Take(5).ToList();

        var agentContext = await _agentManager.ExtractContextForProcessAsync(processName, cancellationToken).ConfigureAwait(false);
        var commContext = await _communicationManager.ExtractContextForProcessAsync(processName, cancellationToken).ConfigureAwait(false);
        var desktop = await _contextEngine.BuildCurrentContextAsync(cancellationToken).ConfigureAwait(false);

        if (_gateway.IsEnabled)
        {
            var aiResult = await TryAiAnalysisAsync(processName, title, friendly, desktop.Summary, agentContext?.Summary, commContext?.Summary, recentForApp, cancellationToken).ConfigureAwait(false);
            if (aiResult is not null)
            {
                await _safetyService.LogAuditAsync("ai.application_intelligence", $"Generated for {processName}", cancellationToken).ConfigureAwait(false);
                return aiResult;
            }
        }

        var intel = BuildHeuristicIntelligence(processName, title, friendly, agentContext?.Summary, commContext?.Summary);
        return await EnrichWithConnectorStateAsync(processName, intel, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ApplicationIntelligence> EnrichWithConnectorStateAsync(
        string processName, ApplicationIntelligence intel, CancellationToken cancellationToken)
    {
        if (!processName.Contains("chrome", StringComparison.OrdinalIgnoreCase) &&
            !processName.Contains("msedge", StringComparison.OrdinalIgnoreCase))
            return intel;

        var connector = _connectorRegistry.GetConnector(WinSparkConstants.BrowserConnectorId);
        if (connector?.IsAvailable != true)
            return intel;

        var state = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
        if (!state.Properties.TryGetValue("domain", out var domain) ||
            !state.Properties.TryGetValue("page", out var page))
            return intel;

        return new ApplicationIntelligence
        {
            ProcessName = intel.ProcessName,
            WindowTitle = intel.WindowTitle,
            FriendlyName = intel.FriendlyName,
            ApplicationType = intel.ApplicationType,
            BusinessPurpose = $"Browsing {domain}",
            Confidence = intel.Confidence,
            Summary = $"Current domain: {domain} — Page: {page}",
            AiReasoning = intel.AiReasoning,
            UsedAiProvider = intel.UsedAiProvider,
            SuggestedAutomations = intel.SuggestedAutomations,
            GeneratedAtUtc = intel.GeneratedAtUtc
        };
    }

    private async Task<ApplicationIntelligence?> TryAiAnalysisAsync(
        string processName, string title, string friendly, string desktopSummary,
        string? agentSummary, string? commSummary,
        IReadOnlyList<Domain.Entities.EventEntity> recentEvents,
        CancellationToken cancellationToken)
    {
        try
        {
            var maxTokensStr = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiMaxTokens, cancellationToken).ConfigureAwait(false);
            var tempStr = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiTemperature, cancellationToken).ConfigureAwait(false);
            var model = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel, cancellationToken).ConfigureAwait(false);

            var eventLines = string.Join("\n", recentEvents.Select(e => $"- {e.EventType}: {e.WindowTitle}"));
            var prompt =
                "Analyze this Windows application context and respond with JSON only:\n" +
                "{ \"applicationType\": \"...\", \"businessPurpose\": \"...\", \"confidence\": 0.0-1.0, \"summary\": \"...\", \"reasoning\": \"...\", " +
                "\"suggestedAutomations\": [{ \"name\": \"...\", \"description\": \"...\", \"triggerProcess\": \"...\", \"actionType\": \"notify|activate|log\" }] }\n\n" +
                $"Process: {processName}\n" +
                $"Window title: {title}\n" +
                $"Friendly name: {friendly}\n" +
                $"Desktop: {desktopSummary}\n" +
                $"Agent context: {agentSummary ?? "none"}\n" +
                $"Communication context: {commSummary ?? "none"}\n" +
                $"Recent events:\n{eventLines}";

            var filtered = _safetyService.FilterSensitiveData(prompt);
            var result = await _gateway.CompleteChatAsync(new ChatCompletionRequest
            {
                SystemPrompt = "You are an enterprise desktop intelligence analyst. Output valid JSON only.",
                Messages = [new ChatMessage { Role = "user", Content = filtered }],
                MaxTokens = int.TryParse(maxTokensStr, out var mt) ? mt : WinSparkConstants.DefaultAiMaxTokens,
                Temperature = double.TryParse(tempStr, out var t) ? t : 0.3,
                Model = GPT55TurboProvider.NormalizeModelName(string.IsNullOrWhiteSpace(model) ? null : model)
            }, cancellationToken).ConfigureAwait(false);

            if (!result.Success)
            {
                _logger.LogWarning("AI application intelligence failed: {Error}", result.ErrorMessage);
                return null;
            }

            return ParseAiIntelligence(processName, title, friendly, result.Content, result.ProviderId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI application intelligence error for {Process}", processName);
            return null;
        }
    }

    private static ApplicationIntelligence? ParseAiIntelligence(string processName, string title, string friendly, string content, string providerId)
    {
        try
        {
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start) return null;

            using var doc = JsonDocument.Parse(content[start..(end + 1)]);
            var root = doc.RootElement;
            var automations = new List<DraftAutomationRule>();
            if (root.TryGetProperty("suggestedAutomations", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var triggerProcess = item.TryGetProperty("triggerProcess", out var tp) ? tp.GetString() ?? processName : processName;
                    var actionType = item.TryGetProperty("actionType", out var at) ? at.GetString() ?? "notify" : "notify";
                    automations.Add(new DraftAutomationRule
                    {
                        Name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "AI Suggestion" : "AI Suggestion",
                        Description = item.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                        Trigger = new AutomationTriggerDefinition
                        {
                            TypeId = AutomationTypeIds.TriggerWindowActivated,
                            Parameters = new() { ["processName"] = triggerProcess }
                        },
                        Actions =
                        [
                            new AutomationActionDefinition
                            {
                                TypeId = actionType == "log" ? AutomationTypeIds.ActionLogEvent : AutomationTypeIds.ActionShowNotification,
                                Parameters = new() { ["message"] = item.TryGetProperty("description", out var m) ? m.GetString() ?? "" : "AI suggested automation" }
                            }
                        ]
                    });
                }
            }

            return new ApplicationIntelligence
            {
                ProcessName = processName,
                WindowTitle = title,
                FriendlyName = friendly,
                ApplicationType = root.TryGetProperty("applicationType", out var appType) ? appType.GetString() ?? "Unknown" : "Unknown",
                BusinessPurpose = root.TryGetProperty("businessPurpose", out var purpose) ? purpose.GetString() ?? "" : "",
                Confidence = root.TryGetProperty("confidence", out var conf) ? conf.GetDouble() : 0.7,
                Summary = root.TryGetProperty("summary", out var sum) ? sum.GetString() ?? "" : "",
                AiReasoning = root.TryGetProperty("reasoning", out var reason) ? reason.GetString() : null,
                SuggestedAutomations = automations,
                UsedAiProvider = true
            };
        }
        catch
        {
            return null;
        }
    }

    private static ApplicationIntelligence BuildHeuristicIntelligence(string processName, string title, string friendly, string? agentSummary, string? commSummary)
    {
        var type = processName.ToLowerInvariant() switch
        {
            var p when p.Contains("excel") => "Spreadsheet",
            var p when p.Contains("outlook") => "Email",
            var p when p.Contains("chrome") || p.Contains("msedge") => "Browser",
            var p when p.Contains("teams") => "Collaboration",
            var p when p.Contains("whatsapp") => "Messaging",
            var p when p.Contains("notepad") => "Text Editor",
            var p when p.Contains("explorer") => "File Manager",
            _ => "Application"
        };

        return new ApplicationIntelligence
        {
            ProcessName = processName,
            WindowTitle = title,
            FriendlyName = friendly,
            ApplicationType = type,
            BusinessPurpose = $"User activity in {friendly}",
            Confidence = 0.55,
            Summary = commSummary ?? agentSummary ?? $"Active: {title}",
            UsedAiProvider = false
        };
    }
}
