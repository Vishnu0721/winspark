# WinSpark AI Architecture Report — Phase 3

## Overview

Phase 3 introduces **WinSpark.AI**, a reusable AI Intelligence Core that transforms winSpark from a monitoring/automation platform into an AI-powered desktop intelligence layer. All Phase 1–2 systems remain intact; AI capabilities are additive.

## Project Structure

```
WinSpark.Domain          — AI interfaces, models, entities, repository contracts
WinSpark.AI              — Gateway, providers, engines, memory, security, agents
WinSpark.Infrastructure  — SQLite repositories, migration 3, DI registration
WinSpark.App             — AI settings tab, natural language UI, metrics
```

## Core Components

### AI Gateway (`AIGateway`)
- Unified entry point for chat and embedding operations
- Provider registration (OpenAI, Anthropic, Gemini, Ollama, Local LLM)
- Active provider selection with automatic failover
- Rate limiting (`RateLimiter`)
- Usage, token, and cost tracking via `AIUsage` table
- Health monitoring per provider

### Context Engine (`DesktopContextEngine`)
Converts raw desktop signals into structured `DesktopContext`:
- Applications, windows, events, notifications
- Automation audit history
- Application knowledge profiles
- Persisted snapshots in `ContextSnapshots`

### Application Profiling (`ApplicationKnowledgeProfileService`)
Learns over time:
- Application purpose inference
- Observed patterns and common controls
- Usage statistics (hourly, activations, opens)
- Behavior history stored in `AIMemory`

### Event Analysis (`EventAnalysisEngine`)
Analyzes window/process events and produces:
- Importance and priority scores
- Suggested actions
- Context summaries
- Profile updates on each event

### Recommendation Engine (`RecommendationEngine`)
Generates automation, productivity, and workflow suggestions from learned profiles. Stored in `Recommendations` with dismiss/accept tracking.

### Intent Processor (`IntentProcessor`)
Converts natural language into `DraftAutomationRule` objects:
- AI-assisted when gateway is enabled
- Heuristic fallback (regex) when AI is disabled
- **User approval required** — no automatic rule execution
- History stored in `IntentHistory`

### Memory (`AIMemoryService`)
SQLite-backed memory for:
- Conversation (`AIConversations`)
- Context, application, and recommendation memory (`AIMemory`)

### Security (`AISafetyLayer`)
- Prompt validation (length, sensitive patterns)
- Sensitive data filtering/redaction
- Provider isolation (per-provider API keys, DPAPI encryption)
- Audit logging to SQLite logs
- User approval gates

### Agents (`AgentManager`)
Built-in agents: Context, Recommendation, Intent. Extensible via `IAgentManager.RegisterAgentAsync`.

## Data Flow

```mermaid
flowchart TD
    A[Window/Process Events] --> B[Event Bus]
    B --> C[EventAnalysisEngine]
    B --> D[DesktopContextEngine]
    C --> E[ApplicationKnowledgeProfile]
    D --> F[ContextSnapshots]
    E --> G[RecommendationEngine]
    H[User NL Input] --> I[IntentProcessor]
    I --> J[Draft Rule - Approval Required]
    K[AI Gateway] --> I
    K --> L[AI Providers]
    L --> M[Usage Tracking]
```

## Database (Migration 3)

| Table | Purpose |
|-------|---------|
| AIProviders | Provider config, encrypted API keys |
| AIUsage | Token/cost tracking |
| AIConversations | Chat memory |
| AIMemory | Context/application/recommendation memory |
| Recommendations | Generated suggestions |
| ContextSnapshots | Desktop context history |
| IntentHistory | NL automation drafts |

## DI Registration

`AddWinSparkInfrastructure()` calls `AddWinSparkAI()` which registers all AI services as singletons plus `AIHostedService`.

## Extensibility

Future application-specific agents (Outlook, WhatsApp, OCR) will:
1. Implement `IAgent` or plugin contracts
2. Consume `IDesktopContextEngine` and `IAIGateway`
3. Register via `IAgentManager` or plugin SDK
4. Store app-specific memory in `AIMemory` with distinct keys

## Integration Points (Non-Breaking)

- Subscribes to existing `IEventBus` (window/process/notification events)
- Uses existing engines: discovery, events, notifications, profiling
- Uses existing `AutomationContext` model
- New AI tab in MainWindow — no changes to existing tabs
