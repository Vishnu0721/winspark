# Plugin Lifecycle Guide

## Lifecycle Stages

```
Discovery → Registration → Initialization → Runtime → Shutdown
```

## 1. Discovery

`PluginHostedService.StartAsync` calls `PluginManager.DiscoverAndRegisterAsync`:

1. `PluginAssemblyLoader` scans plugin directories
2. Each `*.dll` is loaded via isolated `AssemblyLoadContext`
3. Classes implementing `IPlugin` are instantiated (parameterless ctor required)
4. `IApplicationPlugin` instances are fan-registered to all matching sub-interfaces

**Directories scanned:**

- `%LocalAppData%\winSpark\plugins\{PluginName}\`
- `{AppBaseDirectory}\plugins\{PluginName}\`

## 2. Registration

`PluginRegistry.RegisterPluginComponents` registers a plugin into:

| Interface | Registry List |
|-----------|---------------|
| `IEventProvider` | Event provider poll loop |
| `IRuleProvider` | Rule Builder suggested rules |
| `IActionProvider` | Automation component registry |
| `IWindowAnalyzer` | Window intelligence engine |
| `IAutomationProvider` | Legacy (reserved) |

## 3. Initialization

`PluginManager.InitializeAllAsync` calls `InitializeAsync` on each plugin.

Health tracking updates `PluginHealthInfo`:

- `IsInitialized = true`
- `IsHealthy = true/false`
- `LastError` on failure

## 4. Runtime

### Event Polling

`PluginHostedService` polls `IEventProvider.PollEventsAsync` every 5 seconds and publishes results to `IEventBus`.

### Rule Contributions

`IRuleProvider.GetSuggestedRules()` feeds the Rule Builder **Plugin Suggested Rules** panel.

### Window Analysis

`IWindowAnalyzer` plugins are tried before built-in UI Automation fallback.

## 5. Shutdown

On application exit:

1. `PluginHostedService.StopAsync` cancels poll loop
2. `PluginManager.ShutdownAllAsync` calls `ShutdownAsync` in reverse order
3. Health status updated; errors logged as warnings

## Health Monitoring

```csharp
var health = pluginManager.GetPluginHealth();
foreach (var h in health)
{
    Console.WriteLine($"{h.Name} v{h.Version}: healthy={h.IsHealthy}, error={h.LastError}");
}
```

## Sequence Diagram

```
App Startup
    │
    ▼
PluginHostedService.StartAsync
    │
    ├─► DiscoverAndRegisterAsync (load DLLs)
    ├─► InitializeAllAsync (plugin.InitializeAsync)
    └─► Start poll loop (every 5s)
            │
            └─► EventProvider.PollEventsAsync → EventBus

App Shutdown
    │
    ▼
PluginHostedService.StopAsync
    │
    ├─► Cancel poll loop
    └─► ShutdownAllAsync (plugin.ShutdownAsync)
```

## Error Handling

- Per-assembly load failures are logged and skipped
- Per-plugin init failures mark plugin unhealthy but don't block startup
- Event provider poll failures are logged per-provider
