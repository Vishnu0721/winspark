# winSpark

**Windows Observation, Intelligence and Automation Platform**

winSpark is a .NET 8 WPF desktop platform for real-time window observation, UI automation, rule-based workflows, and extensible plugin intelligence — prepared for Phase-3 AI integration.

## Features

- Real-time window discovery and event monitoring
- UI Automation control tree analysis
- Trigger-indexed rule engine with safety policy
- SQLite persistence with schema migrations and retention
- Plugin SDK with sample plugins
- UWP-friendly application name resolution

## Quick Start

```powershell
git clone https://github.com/your-org/winspark.git
cd winspark
dotnet restore
dotnet build
dotnet run --project src/WinSpark.App
```

### WhatsApp webhook automation (main workflow)

1. Launch winSpark — active windows appear in the left panel.
2. Select **WhatsApp**.
3. Click **Refresh chat list**, then pick a chat thread.
4. Enter a **Webhook URL** (GET) and poll interval (default **3 seconds**).
5. Click **Save & start automation** — winSpark polls the webhook and sends non-empty responses to the selected chat.

For local testing, expand **Test with local mock API** and queue a message to `http://localhost:5001/webhook/{ChatName}`.

## Deploy to other PCs (same behavior as your machine)

Package a **self-contained** build — no .NET SDK needed on the target PC:

```powershell
.\scripts\package-winspark.ps1
```

Share `dist\winSpark-test-win-x64.zip`. Testers unzip and run `winSpark.exe`. Full steps are in `TESTERS.txt` inside the zip.

| Rule | Why |
|------|-----|
| **One instance only** | Enforced at startup — prevents port 5001 conflicts and focus chaos |
| **Windows 10 19041+ / Win 11** | Matches the app target; older Windows is blocked at startup |
| **Prefer WhatsApp Light theme** | Most reliable OCR on every PC; Dark is improved but Light is safest for demos |
| **Official zip only** | Share `dist\winSpark-test-win-x64.zip` — same Release bits for every tester |
| **Your chat names** | WhatsApp lists differ per account — type/pick names from *their* sidebar |
| **Monitoring off at startup** | Re-enable after chat ✓ and webhook ✓; avoids surprise WhatsApp focus |
| **One message per chat** | Each chat has its own poll URL and queue — individual delivery only |
| **Refresh vs Monitor** | Refresh = read-only title; Monitor = brief activate + snapshot + return to winSpark |
| **Display 100–150% scale** | WhatsApp OCR/layout uses relative regions; extreme 4K/maximized may need a larger WhatsApp window |

Data (SQLite, settings) is stored per user under `%LocalAppData%\winSpark\` — each Windows user profile is independent.

See [docs/QuickStart.md](docs/QuickStart.md) for detailed setup.

## Solution Structure

| Project | Purpose |
|---------|---------|
| `WinSpark.Domain` | Core contracts, models, enums |
| `WinSpark.Infrastructure` | Engines, data, plugins, automation |
| `WinSpark.App` | WPF host application |
| `WinSpark.PluginSDK` | Plugin development SDK |
| `SampleNotepadPlugin` | Sample plugin — events, rules, analysis |
| `SampleCalculatorPlugin` | Sample plugin — UWP lifecycle demo |
| `WinSpark.Tests` | xUnit test suite |

## Documentation

- [QuickStart](docs/QuickStart.md)
- [Architecture Overview](docs/ArchitectureOverview.md)
- [Development Setup](docs/DevelopmentSetup.md)
- [Plugin SDK Guide](docs/PluginSDKGuide.md)
- [Troubleshooting](docs/Troubleshooting.md)

## Requirements

- Windows 10 19041+ or Windows 11
- .NET 8 SDK
- Visual Studio 2022 or VS Code (optional)

## License

MIT — see project license for details.
