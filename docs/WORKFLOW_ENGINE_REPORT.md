# Workflow Engine Report — Phase 4

## Overview

The `WorkflowDetectionEngine` analyzes sequences of application activations to detect repeated user workflows and suggest automation opportunities.

## Architecture

```
Window/Process Events
    → ApplicationAgentHostedService
    → WorkflowDetectionEngine.RecordStepAsync()
    → WorkflowPatterns table
    → DetectWorkflowsAsync() (sequence mining)
    → DetectedWorkflows table
    → UI / ProductivityAgent / RuleTemplateLibrary
```

## Detection Algorithm

1. **Record** — Each window activation/open event records `(processName, windowTitle)` in `WorkflowPatterns`
2. **Mine** — Sliding windows of length 2–5 over recent process sequences
3. **Group** — Identical sequences grouped by `process1→process2→...` key
4. **Filter** — Sequences occurring ≥2 times are promoted to `DetectedWorkflow`
5. **Score** — Confidence = `min(0.95, 0.4 + occurrences × 0.1)`

## Example Patterns

| Detected Workflow | Steps |
|-------------------|-------|
| Morning routine | `explorer → excel → chrome` |
| Report workflow | `excel → explorer → notepad` |
| ERP access | `chrome → msedge → explorer` |

## Output

Each `DetectedWorkflow` includes:
- Name and step list
- Occurrence count
- Confidence score
- `SuggestedAutomationJson` with `draftOnly: true, requiresApproval: true`

## Performance

- Pattern table pruned to 7-day retention on each record
- Recent query limited to 200 patterns
- Detection runs on-demand (UI refresh) or after sufficient events
- No blocking of event bus handlers

## Integration Points

- **ProductivityAgent** — converts workflows to draft automation rules
- **Agents UI** — "Detect Workflows" button
- **RuleTemplateLibrary** — workflow-based templates (future)

## Future Enhancements

- Time-windowed sequence mining (e.g., within 30-minute sessions)
- Fuzzy matching (same workflow, different process order)
- ML-based workflow clustering via `IAIGateway`
- Auto-suggest templates from high-confidence workflows
