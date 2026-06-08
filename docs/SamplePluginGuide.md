# Sample Plugin Guide

## Included Samples

### SampleNotepadPlugin

**Location:** `plugins/SampleNotepadPlugin/`

**Capabilities:**

| Contract | Implementation |
|----------|----------------|
| `IEventProvider` | Publishes `notepad.plugin.initialized` and heartbeat events |
| `IRuleProvider` | Suggests "Log when Notepad opens" and "Notify on activation" rules |
| `IWindowAnalyzer` | Provides Notepad-specific control tree for profiling |

**Target process:** `notepad.exe`

### SampleCalculatorPlugin

**Location:** `plugins/SampleCalculatorPlugin/`

**Capabilities:**

| Contract | Implementation |
|----------|----------------|
| `IEventProvider` | Publishes lifecycle events (`started`, `poll`, `stopped`) |
| `IRuleProvider` | Suggests "Log Calculator window opened" rule |

**Target process:** `ApplicationFrameHost.exe` (UWP Calculator host)

## Building Samples

```powershell
dotnet build plugins/SampleNotepadPlugin
dotnet build plugins/SampleCalculatorPlugin
```

DLLs and manifests copy to `src/WinSpark.App/plugins/{PluginName}/`.

## Verifying in winSpark

1. Run winSpark
2. Check logs for:
   ```
   Loaded plugin Sample Notepad Plugin v1.0.0
   Loaded plugin Sample Calculator Plugin v1.0.0
   Plugin initialized: Sample Notepad Plugin v1.0.0
   ```
3. Open **Rules** tab → **Plugin Suggested Rules**
4. Select a suggested rule → **Import Selected Rule**
5. Review pre-filled Rule Builder → **Create Rule**

## Creating Your Own Plugin

1. Copy `SampleNotepadPlugin` as a template
2. Rename namespace and plugin ID
3. Update `plugin.json` metadata
4. Implement desired contracts
5. Build and run winSpark

### Minimal Plugin

```csharp
public sealed class HelloPlugin : ApplicationPluginBase, IRuleProvider
{
    public override string Id => "com.example.hello";
    public override string Name => "Hello Plugin";
    public override string Version => "1.0.0";
    public override IReadOnlyList<string> SupportedProcessNames => ["notepad"];

    public IReadOnlyList<AutomationRuleDefinition> GetSuggestedRules() => [];
    public Task<IReadOnlyList<AutomationRuleDefinition>> GetRulesForProcessAsync(
        string processName, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AutomationRuleDefinition>>([]);
}
```

## Code Samples Reference

See full implementations:

- `plugins/SampleNotepadPlugin/NotepadPlugin.cs`
- `plugins/SampleCalculatorPlugin/CalculatorPlugin.cs`
- `plugins/WinSpark.PluginSDK/Examples/PluginContractsReference.cs`
