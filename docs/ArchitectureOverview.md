# Architecture Overview

## Layered Design

```
┌─────────────────────────────────────────┐
│           WinSpark.App (WPF)            │
│  ViewModels · UI · Presentation Mapper  │
└─────────────────┬───────────────────────┘
                  │
┌─────────────────▼───────────────────────┐
│        WinSpark.Infrastructure          │
│  Engines · Automation · Data · Plugins  │
└─────────────────┬───────────────────────┘
                  │
┌─────────────────▼───────────────────────┐
│           WinSpark.Domain                 │
│  Interfaces · Models · Constants          │
└─────────────────────────────────────────┘

┌─────────────────────────────────────────┐
│     Plugins (WinSpark.PluginSDK)          │
│  SampleNotepad · SampleCalculator · ...   │
└─────────────────────────────────────────┘
```

## Core Engines

| Engine | Responsibility |
|--------|----------------|
| Window Discovery | Polls visible windows every ~2s |
| Event Monitoring | Detects open/close/activate/title changes |
| Window Intelligence | UI Automation tree + plugin analyzers |
| Rule Engine | Trigger-indexed automation rules |
| Automation Engine | Action execution via STA thread |
| Notification Monitor | Windows toast observation |
| Retention Service | Purges aged logs/events/audit data |

## Hosted Services

Startup order (via `Microsoft.Extensions.Hosting`):

1. `PluginHostedService` — discover, init, poll event providers
2. `EngineHostedService` — discovery + event monitoring
3. `AutomationHostedService` — rules + notifications
4. `RetentionHostedService` — periodic data purge

## Event Flow

```
Window Discovery → Snapshot → Event Engine → Event Bus → Rule Engine → Actions
                                    ↑
                            Plugin Event Providers
```

## Data Layer

- SQLite with WAL mode (`%LocalAppData%\winSpark\winspark.db`)
- Schema versioning via `DatabaseMigrationService`
- Serilog → file + SQLite log sink

## Plugin Architecture

Plugins are .NET 8 class libraries dropped into `plugins/{PluginName}/` folders. Each plugin implements one or more contracts:

- `IEventProvider` — poll custom events
- `IRuleProvider` — contribute suggested rules
- `IWindowAnalyzer` — extend window intelligence
- `IActionProvider` — register custom automation actions

See [PluginSDKGuide.md](PluginSDKGuide.md) for details.

## Phase-3 Extension Points

AI interfaces defined in `WinSpark.Domain/Interfaces/AI/` (not yet implemented):

- `IAIProvider`
- `IIntentProcessor`
- `IContextAnalyzer`
- `IRecommendationEngine`
