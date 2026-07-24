# Packages winSpark for testers (self-contained win-x64, no .NET SDK required on target PC).
# Phase 5: reliability guardrails run before publish/zip.
#   Guardrails only (no zip):  powershell -File scripts\package-winspark.ps1 -GuardrailsOnly
# Does not modify application source - build + tests (+ optional publish/zip).
param(
    [switch]$GuardrailsOnly
)

$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$AppProject = Join-Path $Root "src\WinSpark.App\WinSpark.App.csproj"
$OutDir = Join-Path $Root "dist\winSpark-test"
$ZipPath = Join-Path $Root "dist\winSpark-test-win-x64.zip"
$Version = Get-Date -Format "yyyyMMdd-HHmm"

Write-Host "==> Building Release (solution)..." -ForegroundColor Cyan
dotnet build (Join-Path $Root "WinSpark.sln") -c Release --no-restore 2>$null
if ($LASTEXITCODE -ne 0) {
    dotnet restore (Join-Path $Root "WinSpark.sln")
    dotnet build (Join-Path $Root "WinSpark.sln") -c Release
    if ($LASTEXITCODE -ne 0) { throw "Build failed." }
}

$TestsProject = Join-Path $Root "tests\WinSpark.Tests\WinSpark.Tests.csproj"
# Phase 5 reliability locks (Phases 1-4) + existing stability/portability suite.
$StabilityTestFilter = @(
    "FullyQualifiedName~WhatsAppReliabilityGuardrail",
    "FullyQualifiedName~OcrImagePreprocessorDarkTheme",
    "FullyQualifiedName~WhatsAppChatNameRules",
    "FullyQualifiedName~WhatsAppRefreshPickerStability",
    "FullyQualifiedName~WhatsAppPortableLayout",
    "FullyQualifiedName~LiveConversationReadyForPaste",
    "FullyQualifiedName~WhatsAppChatOpen",
    "FullyQualifiedName~WhatsAppUnreadChatListParser",
    "FullyQualifiedName~WhatsAppFetchSendOutcome",
    "FullyQualifiedName~WhatsAppFullWindowScreenOcr",
    "FullyQualifiedName~FetchWebhookRelayService",
    "FullyQualifiedName~Browser",
    "FullyQualifiedName~AppObservation",
    "FullyQualifiedName~WindowObservation",
    "FullyQualifiedName~FetchWebhookUrlNormalizer",
    "FullyQualifiedName~FetchWebhook",
    "FullyQualifiedName~WhatsAppMonitorActivity",
    "FullyQualifiedName~WinSparkRuntimeRequirements",
    "FullyQualifiedName~ObservationActionRules"
) -join "|"

Write-Host "==> Running Phase 5 reliability / stability guardrails..." -ForegroundColor Cyan
dotnet test $TestsProject -c Release --no-build `
    --filter $StabilityTestFilter `
    --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw "Reliability guardrails failed - fix before packaging." }

if ($GuardrailsOnly) {
    Write-Host ""
    Write-Host "Guardrails passed. Skipping publish/zip (-GuardrailsOnly)." -ForegroundColor Green
    exit 0
}

Write-Host "==> Publishing self-contained win-x64 to $OutDir ..." -ForegroundColor Cyan
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
dotnet publish $AppProject `
    -c Release `
    -r win-x64 `
    --self-contained true `
    /p:PublishSingleFile=false `
    /p:DebugType=None `
    /p:DebugSymbols=false `
    -o $OutDir
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# Ensure sample plugins are present (WhatsApp path does not require them; app expects folder layout).
$PluginsSrc = Join-Path $Root "src\WinSpark.App\plugins"
$PluginsDst = Join-Path $OutDir "plugins"
if (Test-Path $PluginsSrc) {
    Write-Host "==> Copying plugins..." -ForegroundColor Cyan
    if (Test-Path $PluginsDst) { Remove-Item $PluginsDst -Recurse -Force }
    Copy-Item $PluginsSrc $PluginsDst -Recurse -Force
}

function Test-PublishedTesterLayout {
    param([string]$Dir)
    $required = @(
        "winSpark.exe",
        "winSpark.dll",
        "WinSpark.Domain.dll",
        "WinSpark.Infrastructure.dll",
        "WinSpark.AI.dll",
        "winSpark.runtimeconfig.json",
        "e_sqlite3.dll",
        "TESTERS.txt",
        "plugins\SampleNotepadPlugin\SampleNotepadPlugin.dll",
        "plugins\SampleCalculatorPlugin\SampleCalculatorPlugin.dll"
    )
    foreach ($rel in $required) {
        $full = Join-Path $Dir $rel
        if (-not (Test-Path $full)) {
            throw "Published layout incomplete - missing: $rel"
        }
    }
}

$TestersTxt = @"
winSpark - tester package (built $Version)
==========================================

REQUIREMENTS
  - Windows 10 (19041+) or Windows 11, 64-bit
  - WhatsApp Desktop installed, logged in, window visible (not minimized)
  - Only ONE winSpark instance (app blocks a second launch automatically)
  - Display scale 100%-150% recommended; keep WhatsApp reasonably sized
  - Use chat names from YOUR WhatsApp account (names differ on every PC)
  - Prefer WhatsApp Settings -> Chats -> Theme -> Light for most reliable OCR
    (Dark theme is supported; Light is still the safest for client demos)

----------------------------------------------------------------------
WORKS THE SAME ON OTHER PCs (portability)
----------------------------------------------------------------------

  winSpark does not ship a fixed chat list - each account has different
  groups and contacts. On any machine the flow is identical:

    Refresh chats -> pick or type YOUR chat name -> Verify binding (x2)
    -> Add to Chats -> enable Monitoring -> queue test message

  First launch: Chats list is EMPTY until you click Add to Chats.
  Refresh/Verify alone never adds a chat (same on every PC).

  For reliable results on any PC:
    - Open WhatsApp on the "Chats" tab (full list visible, not search)
    - Do not minimize WhatsApp during Refresh, Verify, or Send
    - Clear the WhatsApp search box before Verify/Send if it still has text
    - After "Refresh chats", winSpark should return to the front automatically
    - If a name looks clipped in the picker, type the full name from WhatsApp
    - Verify/send use the name you typed - they do not depend on OCR alone

  Display: 1920x1080 or 1366x768 with 100%-125% scale is tested; very small
  or maximized-on-4K windows may need a slightly larger WhatsApp window.

----------------------------------------------------------------------
SAME BEHAVIOR AS DEVELOPER (every tester / client)
----------------------------------------------------------------------

  - Use ONLY this zip - do not copy single DLLs from another PC or run
    a Debug build from Visual Studio on a tester machine.
  - Everyone runs the same self-contained Release build (winSpark.exe).
  - Settings and chat bindings live in %LocalAppData%\winSpark\ per
    Windows user - that is expected; follow the same UI steps on each PC.
  - Chat names differ per WhatsApp account; webhook host is always
    localhost:5001 while winSpark is open on that same machine.
  - One winSpark instance only (second launch is blocked by design).
  - Do not mix this zip with older tester folders on the same PC - unzip
    to a fresh folder (e.g. C:\Tools\winSpark-test) and run that exe.

----------------------------------------------------------------------
BROWSER / OUTLOOK / CURSOR / EXPLORER (read-only observation)
----------------------------------------------------------------------

  Same flow on every PC:
    Select the window -> Refresh (title context) -> Monitor (snapshot)

  - Refresh: no focus steal; works from window title when app is not focused
  - Monitor: briefly activates the app, captures UI snapshot, returns to winSpark
  - Chrome minimized: use Monitor (restores Chrome briefly, then winSpark)

  Supported: Chrome/Edge/Firefox, Outlook, File Explorer, Cursor, VS Code, Notepad

----------------------------------------------------------------------
1. INSTALL (PowerShell or File Explorer)
----------------------------------------------------------------------

  Unzip the file you received, then open PowerShell in that folder:

    cd C:\Tools\winSpark-test
    .\winSpark.exe

  (Change the path to wherever you unzipped.)

  Or: double-click winSpark.exe in File Explorer.

  No .NET SDK install needed - this build is self-contained.

  Left panel: hover the thin left edge to open Active Windows, move away to close.
  Select WhatsApp from that list before Verify/Send.

----------------------------------------------------------------------
2. WHATSAPP MONITOR - UI TEST (groups + contacts)
----------------------------------------------------------------------

  Before starting: open WhatsApp Desktop and keep it logged in (Light theme preferred).

  A. Select WhatsApp in the winSpark left panel (Active Windows).

  B. Chat to track
     - Click "Refresh chats"
     - Pick a chat from the list OR type the EXACT name shown in WhatsApp
     - Click "Verify binding" -> wait for green check

  C. Webhook URL (GET)
     - Example for a contact "Varshith CSE-C":
         http://localhost:5001/webhook/Varshith%20CSE-C
     - Example for a group "Infosys":
         http://localhost:5001/webhook/Infosys
     - Spaces in names become %20 in the URL
     - Click "Verify binding" -> wait for green check (HTTP 200 OK)

  C2. Click **Add to Chats** (both checks must be green)
     - The chat appears in the Chats list at the top
     - Verifying alone does NOT add a chat - you must click Add to Chats

  D. Enable the Monitoring toggle (needs at least one chat in the list).

  E. Queue a test message
     - Expand "Local mock API (testing)"
     - Type your message in the text box
     - Click "Queue test message"

  F. Check Activity log (bottom of panel):
       Filter: "All chats" | "Selected chat only" | "Verify & send only"
       Use "Verify & send only" to hide routine poll lines.
       Look for: MSG (received) -> SEND (Delivered / verified)

  G. Repeat steps B-F for:
     - ONE group chat
     - ONE normal contact (1:1 chat)

  H. MULTIPLE CHATS (groups + contacts)
     - Set up chat 1 (steps B-D) - it appears under Chats (name + status)
     - Click "Add chat" - set up chat 2 with its own webhook URL
     - Click "Use" on a chat row to load it into the form below
     - Both chats should show as Enabled (green dot, not Paused)
     - Turn Monitoring ON - each chat polls its own URL (~3s apart)
     - Queue a test message per chat (local mock section)
     - Activity log: try "Verify & send only" to see verify + send lines only

  Each chat = one poll URL = one message queue. Messages go only to that chat.

  I. SAME RESULT ON EVERY PC (reliability checklist)
     - WhatsApp on Chats tab, window visible (not minimized)
     - Exact chat name from YOUR sidebar (Refresh or type manually)
     - Both Verify bindings green before Monitoring ON
     - Do not switch apps during Verify or Send (keep WhatsApp in front)
     - One winSpark instance only
     - If Activity log shows "Skipped - max attempts reached (2/2)":
         turn Monitoring OFF/ON, re-verify, then queue a NEW test message
     - If send fails: re-verify chat + webhook, clear WhatsApp search box,
       then queue again

  Monitoring is OFF at startup (by design) - re-enable after both checks are green.

  Startup does not open WhatsApp automatically - only Verify/Send actions do.

----------------------------------------------------------------------
3. OPTIONAL - COMMAND-LINE TEST (after monitoring is enabled)
----------------------------------------------------------------------

  Replace YourChatName with your exact chat name (URL-encoded if spaces).

  Queue a message via local mock API:

    Invoke-RestMethod -Uri "http://localhost:5001/api/inject/YourChatName" `
      -Method POST -Body "Hello from command line test"

  Example (contact with space):

    Invoke-RestMethod -Uri "http://localhost:5001/api/inject/Varshith%20CSE-C" `
      -Method POST -Body "Hello from command line test"

  Poll webhook manually (usually winSpark polls every 3 seconds):

    Invoke-RestMethod -Uri "http://localhost:5001/webhook/YourChatName" -Method GET

  Example:

    Invoke-RestMethod -Uri "http://localhost:5001/webhook/Infosys" -Method GET

  Using curl.exe instead:

    curl.exe -X POST "http://localhost:5001/api/inject/Infosys" -d "Hello from curl"
    curl.exe "http://localhost:5001/webhook/Infosys"

----------------------------------------------------------------------
4. SECOND MESSAGE TEST (chat closed)
----------------------------------------------------------------------

  1. Send a first message successfully (steps above).
  2. In WhatsApp, close the chat (go back to chat list).
  3. Queue another test message in winSpark.
  4. winSpark should reopen the chat and send again.
     Activity log should show [Send] success, not a reopen failure.
     Brief search/open is normal; paste must only go to the verified chat.

----------------------------------------------------------------------
5. TROUBLESHOOTING
----------------------------------------------------------------------

  Verify chat fails:
    - Use the exact name from WhatsApp search/sidebar
    - Chat must exist on your logged-in account
    - Prefer Light theme; clear search box; keep window visible

  Verify webhook fails:
    - winSpark must be running (mock API on port 5001)
    - Only one winSpark instance open

  Send fails / header OCR empty:
    - Keep WhatsApp visible; do not switch apps during send
    - Switch WhatsApp to Light theme and retry
    - Re-verify both bindings (chat + webhook), then try again

  Skipped - max attempts reached (2/2):
    - Expected safety cap after 2 failed tries on that queue row
    - Monitoring OFF/ON, re-verify, queue a fresh test message

  Refresh chats shows wrong or empty list:
    - WhatsApp must be on Chats tab with several rows visible
    - Click Refresh again; winSpark should come back to front when done
    - Type the exact WhatsApp name manually if the picker label is clipped

  Port 5001 busy:
    - Close all winSpark windows, wait 5 seconds, restart
    - Do not launch winSpark twice (second launch is blocked)

  Second winSpark won't start:
    - Expected - close the running instance first

  SmartScreen / blocked exe:
    - Click "More info" -> "Run anyway" (unsigned local build)

----------------------------------------------------------------------
Build: $Version
"@

Set-Content -Path (Join-Path $OutDir "TESTERS.txt") -Value $TestersTxt -Encoding UTF8

Write-Host "==> Verifying published layout (tester parity)..." -ForegroundColor Cyan
Test-PublishedTesterLayout -Dir $OutDir

Write-Host "==> Creating zip: $ZipPath ..." -ForegroundColor Cyan
$DistDir = Split-Path $ZipPath -Parent
if (-not (Test-Path $DistDir)) { New-Item -ItemType Directory -Path $DistDir | Out-Null }
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
Start-Sleep -Seconds 2
$ZipStage = Join-Path $DistDir "winSpark-test-zipstage"
if (Test-Path $ZipStage) { Remove-Item $ZipStage -Recurse -Force }
robocopy $OutDir $ZipStage /E /NFL /NDL /NJH /NJS /nc /ns /np | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $ZipStage,
    $ZipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
Remove-Item $ZipStage -Recurse -Force -ErrorAction SilentlyContinue

$sizeMb = [math]::Round((Get-Item $ZipPath).Length / 1MB, 1)
Write-Host ""
Write-Host "Done." -ForegroundColor Green
Write-Host "  Folder: $OutDir"
Write-Host "  Zip:    $ZipPath ($sizeMb MB)"
Write-Host "  Run:    $(Join-Path $OutDir 'winSpark.exe')"
