# WinSpark AI Security Report — Phase 3

## Security Principles

1. **No automatic AI actions** — All AI-generated automations require explicit user approval
2. **Provider isolation** — Each provider has separate configuration and encrypted credentials
3. **Defense in depth** — Validation, filtering, rate limiting, and audit logging
4. **Privacy by default** — Sensitive data filtering enabled unless user opts in

## AI Safety Layer

### Prompt Validation
- Rejects empty prompts and prompts exceeding 32,000 characters
- Blocks prompts matching sensitive patterns when `ai.allow_sensitive_data` is false:
  - `password`, `api_key`, `secret`, `token`, `ssn`, `credit card`

### Sensitive Data Filtering
- Regex-based redaction replaces matched patterns with `[REDACTED]`
- Applied before sending prompts to external providers
- Configurable via AI settings tab

### API Key Protection
- Keys stored using Windows DPAPI (`ProtectedData.Protect`) with app-specific entropy
- Keys never logged or included in audit trails
- UI clears API key field after save

### Provider Isolation
- Each provider has independent HTTP client, base URL, model, and credentials
- Failover does not share credentials between providers
- Local LLM and Ollama operate without cloud API keys

### Rate Limiting
- Configurable requests-per-minute (default: 60)
- Prevents runaway token consumption
- Returns clear error when limit exceeded

### Audit Logging
All AI operations logged to SQLite `Logs` table with source `WinSpark.AI`:
- `intent.processed`
- `intent.approved`
- Provider failures (via gateway warning logs)

### User Approval Gates
| Action | Auto-Execute | Approval |
|--------|-------------|----------|
| Context capture | Yes (read-only) | N/A |
| Event analysis | Yes (read-only) | N/A |
| Recommendations | Yes (display only) | Dismiss/accept |
| Draft rule generation | No | Preview shown |
| Rule activation | **No** | Explicit approve button |
| Automation execution | **No** | Existing safety policy |

`IAISafetyService.RequestUserApprovalAsync` returns false by default — UI approval buttons are the enforcement mechanism.

## Threat Model Considerations

| Threat | Mitigation |
|--------|-----------|
| API key exfiltration | DPAPI encryption, no logging |
| Prompt injection | System prompts scoped; draft rules not auto-executed |
| Data leakage to cloud | Sensitive filter, opt-in for raw data |
| Cost abuse | Rate limiting, usage tracking |
| Unauthorized automation | Approval gate + existing `AutomationSafetyPolicy` |

## Compliance Notes

- AI can be fully disabled via settings (`ai.enabled = false`)
- All AI data stored locally in SQLite
- No telemetry sent to winSpark servers
- User controls which provider receives data

## Future Security Enhancements

- WPF modal confirmation dialog for `RequestUserApprovalAsync`
- Per-provider token budgets
- Prompt sandboxing for plugin agents
- Content security policy for agent outputs
