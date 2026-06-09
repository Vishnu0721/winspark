# Application Agents Report — Phase 4

## Overview

Phase 4 introduces **Application Intelligence Agents** — specialized agents that understand specific Windows applications. Built on the Phase 3 AI Core without modifying existing APIs.

## Agent Framework

| Component | Location | Purpose |
|-----------|----------|---------|
| `IApplicationAgent` | `WinSpark.Domain/Interfaces/Agents/` | Extended agent contract |
| `ApplicationAgentBase` | `WinSpark.AI/Agents/Application/` | Abstract base with process matching |
| `ApplicationAgentManager` | `WinSpark.AI/Agents/Application/` | Orchestrates all application agents |
| `AgentRegistry` | `WinSpark.AI/Agents/Application/` | Package metadata and installation tracking |
| `AgentHealthMonitoring` | `WinSpark.AI/Agents/Application/` | Health checks and metrics |
| `AgentMarketplaceFoundation` | `WinSpark.AI/Agents/Application/` | Future marketplace support |

## Built-In Agents

### Explorer Agent (`explorer-agent`)
- Current folder extraction from window title
- Recent and frequent folder tracking via `AIMemory`
- Recommendations for shortcuts and workflow automation

### Notepad Agent (`notepad-agent`)
- Document detection from window titles
- Open and recent document tracking
- Usage pattern recommendations

### Browser Agent (`browser-agent`)
- Chrome, Edge, Firefox support
- Active tab, domain, and page extraction
- Security alerts for sensitive domains
- Privacy warnings

### Productivity Agent (`productivity-agent`)
- Application switching analysis
- Repetitive action detection
- Productivity score calculation
- Workflow interruption tracking

## Agent Contract

Each agent provides:
- **Application Detection** — `SupportsProcess()`
- **Context Extraction** — `ExtractContextAsync()`
- **Recommendations** — `GetAgentRecommendationsAsync()`
- **Suggested Automations** — `GetSuggestedAutomationsAsync()` (draft only)
- **Rule Templates** — `GetRuleTemplatesAsync()`

## Integration

- Subscribes to `IEventBus` via `ApplicationAgentHostedService`
- Records workflow steps on window/process events
- Registers with existing `IAgent` for backward compatibility
- Uses `IAISafetyService` for audit logging

## Database (Migration 4)

- `ApplicationAgents` — installed agent registry
- `AgentRecommendations` — per-agent suggestions
- `DetectedWorkflows` — discovered workflow patterns
- `WorkflowPatterns` — raw step sequences
- `AgentMetrics` — health and performance metrics

## Security

All agent automations are **draft only**. User approval required via Agents tab. All approvals audit-logged. No autonomous execution.

## Extensibility

Future agents (Outlook, WhatsApp, Teams, ERP) implement `IApplicationAgent` and register via:
```csharp
services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationAgent, OutlookAgent>());
```

Or ship as marketplace packages via `AgentRegistry.RegisterPackageAsync()`.
