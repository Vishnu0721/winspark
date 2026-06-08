// This file documents the plugin contracts defined in WinSpark.Domain.
// Plugin authors reference WinSpark.PluginSDK which transitively references WinSpark.Domain.

/*
 * IPlugin — Base contract (Id, Name, Version, Description, Initialize, Shutdown)
 *
 * IApplicationPlugin : IPlugin
 *   - SupportedProcessNames, SupportsProcess()
 *
 * IEventProvider : IApplicationPlugin
 *   - ProvidedEventTypes, PollEventsAsync() → BusEvent list
 *
 * IRuleProvider : IApplicationPlugin
 *   - GetSuggestedRules(), GetRulesForProcessAsync()
 *
 * IWindowAnalyzer : IPlugin
 *   - CanAnalyze(WindowInfo), AnalyzeAsync() → WindowIntelligenceResult
 *
 * IActionProvider : IApplicationPlugin
 *   - Actions (IAutomationAction list), ExecuteActionAsync()
 *
 * Example — minimal event provider:
 *
 * public sealed class MyPlugin : ApplicationPluginBase, IEventProvider
 * {
 *     public override string Id => "com.example.myplugin";
 *     public override string Name => "My Plugin";
 *     public override string Version => "1.0.0";
 *     public override IReadOnlyList<string> SupportedProcessNames => ["myapp"];
 *     public IReadOnlyList<string> ProvidedEventTypes => ["myapp.custom"];
 *
 *     public Task<IReadOnlyList<BusEvent>> PollEventsAsync(CancellationToken ct = default)
 *         => Task.FromResult<IReadOnlyList<BusEvent>>([]);
 * }
 */

namespace WinSpark.PluginSDK.Examples;

/// <summary>
/// Marker type for SDK documentation. See source comments for contract reference.
/// </summary>
public static class PluginContractsReference;
