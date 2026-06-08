# Troubleshooting

## Build Issues

### Missing .NET 8 SDK

```
error NETSDK1045: The current .NET SDK does not support targeting .NET 8.0
```

Install .NET 8 SDK and verify with `dotnet --version`.

### NuGet Restore Failures

```powershell
dotnet nuget locals all --clear
dotnet restore WinSpark.sln
```

## Startup Issues

### Database Table Errors on First Launch

If you see `no such table` errors, delete the database and restart:

```powershell
Remove-Item "$env:LOCALAPPDATA\winSpark\winspark.db" -ErrorAction SilentlyContinue
```

winSpark will recreate all tables on next launch.

### Application Fails to Start

Check logs at `%LocalAppData%\winSpark\logs\winspark-*.log` for `[FTL]` or `[ERR]` entries.

## Plugin Issues

### Plugins Not Loading

1. Verify DLL exists in `{app}\plugins\{PluginName}\`
2. Check `plugin.json` is alongside the DLL
3. Ensure plugin class implements `IPlugin` with parameterless constructor
4. Review logs for `Failed to load plugin assembly` warnings

### Plugin Suggested Rules Not Appearing

1. Confirm plugin implements `IRuleProvider`
2. Open **Rules** tab → check **Plugin Suggested Rules** section
3. Restart app after adding new plugins

## UWP Name Resolution

### Calculator Shows Wrong Name

Calculator runs inside `ApplicationFrameHost.exe`. winSpark resolves the display name from the window title. Ensure the Calculator window title is visible (not minimized to tray).

## Performance

### High CPU Usage

Discovery runs every ~2 seconds. This is expected. Adjust `WinSparkConstants.DefaultDiscoveryIntervalMs` only if needed.

### Large Database

Configure retention in the **Safety** tab (30/60/90 days) or click **Apply Retention Now**.

## Getting Help

1. Check [ArchitectureOverview.md](ArchitectureOverview.md)
2. Review [PluginSDKGuide.md](PluginSDKGuide.md)
3. Run `dotnet test` to verify your environment
