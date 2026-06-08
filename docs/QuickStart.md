# Quick Start

## 1. Prerequisites

Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and verify:

```powershell
dotnet --version
```

## 2. Build

```powershell
dotnet restore WinSpark.sln
dotnet build WinSpark.sln
```

## 3. Run

```powershell
dotnet run --project src/WinSpark.App
```

On first launch winSpark will:

1. Create `%LocalAppData%\winSpark\winspark.db`
2. Apply schema migrations
3. Discover plugins from `{app}\plugins\` and `%LocalAppData%\winSpark\plugins\`
4. Start background engines

## 4. Verify Plugins

Open **Rules** tab → **Plugin Suggested Rules** section. You should see rules from:

- Sample Notepad Plugin
- Sample Calculator Plugin

## 5. Test Window Detection

1. Open Notepad and Calculator
2. Confirm they appear in the left panel with friendly names
3. Calculator should display as **Calculator** (not "UWP App")
4. Check **Events** tab for real-time events

## 6. Run Tests

```powershell
dotnet test WinSpark.sln
```

Expected: **41+ tests passing**.
