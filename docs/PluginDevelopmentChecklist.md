# Plugin Development Checklist

## Before You Start

- [ ] .NET 8 SDK installed
- [ ] winSpark builds and runs locally
- [ ] Read [PluginSDKGuide.md](PluginSDKGuide.md)
- [ ] Review sample plugins

## Project Setup

- [ ] Class library targeting `net8.0`
- [ ] Reference `WinSpark.PluginSDK`
- [ ] Unique plugin ID (reverse-DNS: `com.company.pluginname`)
- [ ] Parameterless public constructor on plugin class

## Implementation

- [ ] Implement `IPlugin` (or extend `PluginBase`)
- [ ] Set `Id`, `Name`, `Version`, `Description`
- [ ] Implement `InitializeAsync` — acquire resources
- [ ] Implement `ShutdownAsync` — release resources
- [ ] If app-specific: implement `IApplicationPlugin.SupportedProcessNames`

### Optional Contracts

- [ ] `IEventProvider` — custom events with fast `PollEventsAsync`
- [ ] `IRuleProvider` — suggested rules with built-in TypeIds
- [ ] `IWindowAnalyzer` — app-specific control intelligence
- [ ] `IActionProvider` — custom automation actions

## Manifest

- [ ] Create `plugin.json` alongside DLL
- [ ] Fill `metadata` (id, name, description, author)
- [ ] Set `version.minimumWinSparkVersion`
- [ ] List `compatibility.supportedProcessNames`
- [ ] List `compatibility.providedCapabilities`

## Testing

- [ ] Build plugin without errors
- [ ] Copy to `plugins/{PluginName}/` folder
- [ ] Start winSpark — verify load log messages
- [ ] Verify health: no init errors in logs
- [ ] Test suggested rules in Rule Builder (if `IRuleProvider`)
- [ ] Test events in log output (if `IEventProvider`)
- [ ] Graceful shutdown — no exceptions in logs

## Quality

- [ ] No blocking calls in `PollEventsAsync`
- [ ] No hardcoded paths — use `Environment.GetFolderPath`
- [ ] Handle `CancellationToken` in async methods
- [ ] Log meaningful errors (don't swallow exceptions silently)
- [ ] Document public API in README

## Marketplace Readiness

- [ ] Semantic versioning (major.minor.patch)
- [ ] `plugin.json` with full metadata
- [ ] Dependencies declared in manifest
- [ ] Release notes in `version.releaseNotes`
- [ ] Tested on Windows 10 19041+ and Windows 11

## Submission (Future)

- [ ] Package as `{PluginName}.zip` with DLL + plugin.json
- [ ] Include README with capabilities and requirements
- [ ] Sign assembly (recommended for enterprise)
