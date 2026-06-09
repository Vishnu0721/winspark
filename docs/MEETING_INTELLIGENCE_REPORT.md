# Meeting Intelligence Report

**Date:** June 8, 2026  
**Phase:** 5 — Meeting Intelligence Engine  
**Status:** Complete

## Overview

The `MeetingAnalysisEngine` provides meeting awareness across communication platforms by analyzing `ConversationContext` and `MessageContext` data from Outlook, Teams, and other agents. It detects active meetings, missed follow-ups, recurring patterns, and generates recommendations.

## Detection Capabilities

### Upcoming / Active Meetings
- Detects `ConversationType == "meeting"` with `IsActive == true`
- Identifies meeting-related window titles (meeting, calendar, standup, sync, call)
- Status: `InProgress`, InsightType: `Upcoming`

### Missed Meetings
- Detects meeting-related contexts where the window is no longer active
- Flags potential missed follow-up when meeting window closes without action
- Status: `Ended`, InsightType: `Missed`

### Meeting Patterns
- Identifies multiple meeting contexts across agents
- Suggests focus time blocking between recurring meetings
- InsightType: `Pattern`

### Meeting Recommendations
- **Prepare meeting notes** — when an active meeting is detected
- **Defer non-urgent items** — when high-priority messages exist during an active meeting
- InsightType: `Recommendation`

## Data Flow

```
Window Event (activated/title_changed)
    → Communication Agent extracts ConversationContext
    → MeetingAnalysisEngine.AnalyzeMeetingsAsync()
        → Detect active meetings
        → Detect missed meetings
        → Detect patterns
        → Generate recommendations
    → Persist to MeetingInsights table
    → Display in Communications tab UI
```

## Persistence

`MeetingInsightEntity` stored in `MeetingInsights` table:
- `InsightId`, `AgentId`, `Title`, `Platform`
- `ScheduledAtUtc`, `Status`, `InsightType`
- `Description`, `Confidence`, `GeneratedAtUtc`

Repository: `IMeetingInsightRepository` / `MeetingInsightRepository`

## Security

- Read-only observation — no calendar modifications
- No automatic meeting joins or responses
- All insights are informational; user decides actions
- Audit trail via communication agent context observation logs

## Platform Coverage

| Platform | Meeting Detection Source |
|----------|-------------------------|
| Outlook | Calendar/meeting window titles |
| Teams | Active call/meeting windows |
| Cross-platform | Pattern and recommendation engine |

## Test Coverage

- `ConversationAnalysisEngineTests` — priority scoring with meeting contexts
- `CommunicationMigrationTests` — MeetingInsights table creation
- Integration via `RefreshMeetingInsightsCommand` in Communications UI
