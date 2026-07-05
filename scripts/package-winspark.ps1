# Packages winSpark for testers (self-contained win-x64, no .NET SDK required on target PC).
# Does not modify application source — build + publish + zip only.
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

$TestersTxt = @"
winSpark — tester package (built $Version)
==========================================

REQUIREMENTS
  - Windows 10 (19041+) or Windows 11, 64-bit
  - WhatsApp Desktop installed, logged in, window visible (not minimized)
  - Run only ONE winSpark instance at a time
  - Display scale 100%-150% recommended; keep WhatsApp reasonably sized

INSTALL
  1. Unzip this folder anywhere (e.g. C:\Tools\winSpark-test)
  2. Run winSpark.exe (no .NET install needed — self-contained)

WHATSAPP MONITOR — QUICK TEST (groups + contacts)
  1. Open WhatsApp Desktop first
  2. In winSpark left panel, select WhatsApp
  3. Refresh chats → pick OR type exact chat name as shown in WhatsApp
  4. Verify binding (chat) — wait for green check
  5. Webhook URL: http://localhost:5001/webhook/YourChatName
     (use your exact chat name; spaces become %20 in URL)
  6. Verify binding (webhook) — wait for green check
  7. Enable Monitoring toggle
  8. Expand "Local mock API (testing)" → type a message → Queue test message
  9. Activity log should show [Message] Received → [Send] Delivered

TEST BOTH
  - One GROUP (e.g. your team group)
  - One CONTACT (1:1 chat)
  Re-verify each chat name on YOUR WhatsApp account (names differ per user).

TROUBLESHOOTING
  - Verify fails: use exact sidebar/search name; chat must exist on your account
  - Send fails: keep WhatsApp open; do not click away during send
  - Port 5001 busy: close other winSpark instances
  - After send, if you closed the chat in WhatsApp, next message will reopen automatically

Support build: $Version
"@

Set-Content -Path (Join-Path $OutDir "TESTERS.txt") -Value $TestersTxt -Encoding UTF8

Write-Host "==> Creating zip: $ZipPath ..." -ForegroundColor Cyan
$DistDir = Split-Path $ZipPath -Parent
if (-not (Test-Path $DistDir)) { New-Item -ItemType Directory -Path $DistDir | Out-Null }
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
Start-Sleep -Seconds 2
Compress-Archive -Path (Join-Path $OutDir "*") -DestinationPath $ZipPath -CompressionLevel Optimal

$sizeMb = [math]::Round((Get-Item $ZipPath).Length / 1MB, 1)
Write-Host ""
Write-Host "Done." -ForegroundColor Green
Write-Host "  Folder: $OutDir"
Write-Host "  Zip:    $ZipPath ($sizeMb MB)"
Write-Host "  Run:    $(Join-Path $OutDir 'winSpark.exe')"
