# Communication Agents Report

**Date:** June 8, 2026  
**Phase:** 5 — Communication Intelligence Agents  
**Status:** Complete

## Overview

Phase 5 adds communication intelligence on top of the existing Phase 4 application agent architecture. Four communication agents monitor desktop windows for Outlook, Teams, WhatsApp Desktop, and Slack. All actions are read-only observations, draft responses, and draft automations requiring explicit user approval.

## Architecture

```
ICommunicationAgent (extends IAgent)
    └── CommunicationAgentBase
            ├── OutlookAgent
            ├── TeamsAgent
            ├── WhatsAppAgent
            └── SlackAgent

ICommunicationAgentManager → CommunicationAgentManager
IConversationAnalysisEngine → ConversationAnalysisEngine
IMeetingAnalysisEngine → MeetingAnalysisEngine
IActionItemEngine → ActionItemEngine
CommunicationAgentHostedService (event-driven context observation)
```

## Agents

| Agent | ID | Processes | Capabilities |
|-------|-----|-----------|--------------|
| Outlook Agent | `outlook-agent` | OUTLOOK, olk | Email detection, inbox monitoring, thread analysis, priority detection, meeting detection, suggested replies, draft automations |
| Teams Agent | `teams-agent` | Teams, ms-teams | Chat context, meetings, notifications, mentions, conversation summaries, action suggestions |
| WhatsApp Agent | `whatsapp-agent` | WhatsApp | Conversation detection, unread messages, summaries, context extraction, suggested responses (no auto-send) |
| Slack Agent | `slack-agent` | slack | Channels, mentions, threads, summaries, recommendations |

## Domain Models

- `ConversationContext` — active conversation/email/meeting window state
- `MessageContext` — individual message/email preview with unread/mention/priority flags
- `CommunicationInsights` — aggregated unread, mention, meeting, and priority metrics
- `ConversationSummary` — analysis output with action items, follow-ups, risks
- `MeetingInsight` — upcoming, missed, pattern, and recommendation insights
- `ExtractedActionItem` — tasks, deadlines, follow-ups, approvals
- `DraftResponse` — suggested replies (never sent automatically)
- `CommunicationRecommendation` — user-approval-gated suggestions

## Database (Migration 5)

| Table | Purpose |
|-------|---------|
| `CommunicationContexts` | Persisted conversation context snapshots |
| `ConversationSummaries` | Generated conversation summaries |
| `MeetingInsights` | Meeting detection and recommendations |
| `ActionItems` | Extracted tasks and follow-ups |
| `CommunicationRecommendations` | Agent recommendations |

Schema version: **5**

## Security Invariants

1. **No autonomous message sending** — WhatsApp, Teams, Slack, Outlook responses are draft-only
2. **No autonomous email sending** — Outlook draft responses require manual send
3. **No autonomous approval actions** — all automations are drafts until user approves
4. **Audit logging** — all context extraction, approvals, and agent startup events are audited via `IAISafetyService`

## UI

New **Communications** tab displays:
- Communication agents
- Emails and messages
- Meeting insights
- Action items
- Conversation summaries
- Draft responses (view + approve)
- Recommendations
- Suggested automations (approve only)

## Integration Points

- Subscribes to `window.activated`, `window.title_changed`, `notification.received` on `IEventBus`
- Uses `IWindowDiscoveryEngine` for window title/process detection
- Persists via SQLite repositories in `WinSpark.Infrastructure`
- Registered in `AddWinSparkAI()` via `TryAddEnumerable` pattern

## File Locations

| Layer | Path |
|-------|------|
| Interfaces | `src/WinSpark.Domain/Interfaces/Agents/ICommunicationAgent*.cs` |
| Models | `src/WinSpark.Domain/Models/Communication/` |
| Entities | `src/WinSpark.Domain/Entities/Communication*.cs`, `ActionItemEntity.cs`, etc. |
| Agents | `src/WinSpark.AI/Agents/Communication/` |
| Hosted Service | `src/WinSpark.AI/Hosting/CommunicationAgentHostedService.cs` |
| Repositories | `src/WinSpark.Infrastructure/Repositories/` |
| UI | `src/WinSpark.App/ViewModels/MainViewModel.Communications.cs`, `MainWindow.xaml` |
