# Plugin SDK Guide

## Overview

The **WinSpark.PluginSDK** provides base classes, manifest support, and documentation for building winSpark plugins.

## Contracts (WinSpark.Domain)

| Interface | Extends | Purpose |
|-----------|---------|---------|
| `IPlugin` | — | Base lifecycle (Id, Name, Version, Init, Shutdown) |
| `IApplicationPlugin` | `IPlugin` | Process targeting |
| `IEventProvider` | `IApplicationPlugin` | Poll custom events → Event Bus |
| `IRuleProvider` | `IApplicationPlugin` | Suggest automation rules |
| `IWindowAnalyzer` | `IPlugin` | Extend window intelligence |
| `IActionProvider` | `IApplicationPlugin` | Register custom actions |

## SDK Base Classes

```csharp
using WinSpark.PluginSDK.Base;

public sealed class MyPlugin : ApplicationPluginBase, IEventProvider
{
    public override string Id => "com.example.myplugin";
    public override string Name => "My Plugin";
    public override string Version => "1.0.0";
    public override IReadOnlyList<string> SupportedProcessNames => ["myapp"];

    public IReadOnlyList<string> ProvidedEventTypes => ["myapp.event"];

    public Task<IReadOnlyList<BusEvent>> PollEventsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<BusEvent>>([]);
}
```

## Project Setup

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\WinSpark.PluginSDK\WinSpark.PluginSDK.csproj" />
  </ItemGroup>
</Project>
```

## Plugin Manifest (`plugin.json`)

```json
{
  "metadata": {
    "id": "com.example.myplugin",
    "name": "My Plugin",
    "description": "Does something useful",
    "author": "Your Name",
    "category": "Productivity"
  },
  "version": {
    "version": "1.0.0",
    "minimumWinSparkVersion": "1.0.0"
  },
  "compatibility": {
    "supportedProcessNames": ["myapp"],
    "providedCapabilities": ["events", "rules"]
  }
}
```

## Deployment

Copy your plugin to either:

- `{winSpark install}\plugins\{PluginName}\YourPlugin.dll`
- `%LocalAppData%\winSpark\plugins\{PluginName}\YourPlugin.dll`

Include `plugin.json` in the same folder.

## Architecture

```
                    ┌──────────────────┐
                    │  PluginHosted    │
                    │    Service       │
                    └────────┬─────────┘
                             │
              ┌──────────────┼──────────────┐
              ▼              ▼              ▼
        PluginManager   PluginRegistry   EventBus
              │              │
              ▼              ▼
        AssemblyLoader   RuleProviders
                         ActionProviders
                         EventProviders
                         WindowAnalyzers
```

## Best Practices

1. Use unique plugin IDs (reverse-DNS format)
2. Implement `ShutdownAsync` to release resources
3. Keep `PollEventsAsync` fast (< 100ms)
4. Use built-in trigger/condition/action TypeIds in suggested rules
5. Ship a `plugin.json` manifest for marketplace readiness
6. Test with sample plugins as reference

## Related Docs

- [PluginLifecycleGuide.md](PluginLifecycleGuide.md)
- [SamplePluginGuide.md](SamplePluginGuide.md)
- [PluginDevelopmentChecklist.md](PluginDevelopmentChecklist.md)
