# AI Validation Report

**Date:** June 8, 2026  
**Evidence:** `docs/validation-evidence.json` → `ai_validation`

---

## Provider Status

| Provider | Configured | Healthy | Message |
|----------|-----------|---------|---------|
| OpenAI | In DI | Not tested individually | Requires API key |
| Anthropic | In DI | Not tested individually | Requires API key |
| Gemini | In DI | Not tested individually | Requires API key |
| Ollama | In DI | **NO** | `localhost:11434` connection refused |
| Local LLM | In DI | Not tested | Fallback provider |

```json
"ai_gateway": {
  "enabled": false,
  "activeProvider": null,
  "ollamaHealthy": false,
  "ollamaMessage": "No connection could be made because the target machine actively refused it. (localhost:11434)",
  "providersChecked": 5
}
```

---

## Desktop Context Engine — **PASS**

```
Summary: "Active: — No window. 11 windows, 20 recent events."
isMock: false
```

Real Win32 discovery + event history. No test doubles.

---

## Intent Processor — **PASS** (Heuristic)

**Input:** `"when notepad opens show a notification"`

| Field | Value |
|-------|-------|
| pass | true |
| hasDraftRule | true |
| triggerProcess | notepad |
| action | show_notification |

**Root cause of prior failure:** Regex required `"when i open"` — fixed to accept `"when notepad opens"`.

**Source:** `IntentProcessor.ParseHeuristic()` + `IntentProcessorRelaxedTests`

---

## Recommendation Engine — **PASS**

- Profile-heuristic recommendations from real application usage
- 4 application profiles loaded
- Not LLM-generated on this run (DB empty + AI disabled)

---

## Memory Service — **PASS**

Round-trip save/read of `validation:test` key in AIMemory table.

---

## Workflow Detection — **PASS** (Infrastructure)

Engine records steps; 0 workflows detected (requires ≥2 repeated sequences in 7-day window).

---

## AI Pipeline When Provider Available

```
Desktop Context (IDesktopContextEngine)
  ↓
AI Analysis (IAIGateway.CompleteChatAsync) — blocked: AI disabled, Ollama down
  ↓
Recommendation (IRecommendationEngine) — heuristic fallback ✅
  ↓
Draft Automation (IIntentProcessor) — heuristic fallback ✅
```

---

## Enabling Ollama for Full LLM Validation

```powershell
# Install and start Ollama
ollama serve
ollama pull llama3.2

# In winSpark UI: AI tab → Enable AI → Provider: Ollama → Save
# Or set via settings DB
```

Then re-run:
```powershell
dotnet test --filter "FullyQualifiedName~RealWorldValidationHarness"
```

Expected: `ai_gateway.ollamaHealthy: true`

---

## Pass/Fail Summary

| Component | Verdict |
|-----------|---------|
| Desktop Context Engine | **PASS** |
| Intent Processor (heuristic) | **PASS** |
| Intent Processor (LLM) | **FAIL** (no provider running) |
| Recommendation Engine | **PASS** (heuristic) |
| Memory Service | **PASS** |
| Ollama Provider | **FAIL** (not running) |
| Overall AI | **PARTIAL** |
