# Development Setup

## IDE Setup

### Visual Studio 2022

1. Install workload: **.NET desktop development**
2. Open `WinSpark.sln`
3. Set `WinSpark.App` as startup project
4. Press F5

### VS Code / Cursor

```powershell
dotnet restore
dotnet build
dotnet run --project src/WinSpark.App
```

## Project Dependencies

```
WinSpark.App
  └── WinSpark.Infrastructure
        └── WinSpark.Domain

SampleNotepadPlugin / SampleCalculatorPlugin
  └── WinSpark.PluginSDK
        └── WinSpark.Domain
```

## Plugin Development Workflow

1. Create a class library targeting `net8.0`
2. Reference `WinSpark.PluginSDK`
3. Implement plugin contracts (see `plugins/SampleNotepadPlugin/`)
4. Add `plugin.json` manifest
5. Build — output copies to `src/WinSpark.App/plugins/{PluginName}/`
6. Run winSpark — plugin auto-discovered at startup

## Configuration Paths

| Path | Purpose |
|------|---------|
| `%LocalAppData%\winSpark\winspark.db` | SQLite database |
| `%LocalAppData%\winSpark\logs\` | Serilog rolling files |
| `%LocalAppData%\winSpark\plugins\` | User-installed plugins |
| `{app}\plugins\` | Bundled/sample plugins |

## Running Tests

```powershell
# All tests
dotnet test

# Specific category
dotnet test --filter "FullyQualifiedName~UwpPackageResolver"
dotnet test --filter "FullyQualifiedName~Plugin"
```

## Build Configurations

| Config | Use |
|--------|-----|
| Debug | Development with full logging |
| Release | Production deployment |

```powershell
dotnet build -c Release
dotnet publish src/WinSpark.App -c Release -o ./publish
```
