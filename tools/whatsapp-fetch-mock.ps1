# Queue test messages into WinSpark's built-in mock API (port 5001).
# WinSpark must be running — mock starts with the app.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File tools/whatsapp-fetch-mock.ps1
#   powershell -ExecutionPolicy Bypass -File tools/whatsapp-fetch-mock.ps1 -Group winspark -Count 0
#   powershell -ExecutionPolicy Bypass -File tools/whatsapp-fetch-mock.ps1 -Group winspark -Count 500 -DelayMs 0
#
# Params:
#   -Group    WhatsApp group name (default: winspark)
#   -Count    Messages to queue. 0 = unlimited loop until Ctrl+C (default: 50)
#   -DelayMs  Pause between single injects in loop mode (default: 250)
#   -BatchSize Lines per inject-batch call in bulk mode (default: 100)
#   -Mode     bulk | loop | one  (default: bulk when Count > 1, else one)

param(
    [string]$Group = 'winspark',
    [switch]$RoundRobin,
    [int]$Count = 50,
    [int]$DelayMs = 250,
    [int]$BatchSize = 100,
    [ValidateSet('bulk', 'loop', 'one')]
    [string]$Mode = ''
)

$ErrorActionPreference = 'Stop'
$base = 'http://localhost:5001'
$groupEnc = [Uri]::EscapeDataString($Group)
$injectUrl = if ($RoundRobin) { "$base/api/inject" } else { "$base/api/inject/$groupEnc" }
$batchUrl = if ($RoundRobin) { "$base/api/inject-batch" } else { "$base/api/inject-batch/$groupEnc" }
$statusUrl = "$base/api/status"

function Test-MockApi {
    try {
        $status = Invoke-RestMethod -Method GET -Uri $statusUrl -TimeoutSec 3
        Write-Host "Mock API OK - port $($status.port), queued total: $($status.queued)"
        if ($status.sharedInject -ne $true) {
            Write-Host "WARNING: shared /api/inject not available — close WinSpark, rebuild, restart."
        }
        elseif ($status.roundRobinOrder -and $RoundRobin) {
            Write-Host "Round-robin order: $($status.roundRobinOrder -join ' -> ')"
        }
        if ($status.groups) {
            $status.groups.PSObject.Properties | ForEach-Object {
                Write-Host "  $($_.Name): $($_.Value) pending"
            }
        }
        return $true
    }
    catch {
        Write-Host "Cannot reach $base - start WinSpark first (close duplicate instances if port 5001 is stuck)."
        Write-Host $_.Exception.Message
        return $false
    }
}

function New-TestLine([int]$n) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'
    $samples = @(
        "hello $n @ $ts",
        "ping $n",
        "test line $n - fetch webhook",
        "msg#$n $(Get-Random -Maximum 99999)",
        "unicode $n - cafe naive",
        "long $n - $(('x' * 40))",
        "retry-check $n",
        "npm $n",
        "hwr $n",
        "batch $n"
    )
    return $samples[$n % $samples.Count]
}

if (-not (Test-MockApi)) { exit 1 }

if ([string]::IsNullOrWhiteSpace($Mode)) {
    if ($Count -eq 1) { $Mode = 'one' }
    elseif ($Count -eq 0) { $Mode = 'loop' }
    else { $Mode = 'bulk' }
}

switch ($Mode) {
    'one' {
        $body = New-TestLine 1
        $r = Invoke-RestMethod -Method POST -Uri $injectUrl -Body $body
        if ($RoundRobin) {
            Write-Host "Queued 1 -> group $($r.group) (order: $($r.order -join ' -> '))"
        }
        else {
            Write-Host "Queued 1 -> $($r.queued) pending for $Group"
        }
    }
    'bulk' {
        $remaining = $Count
        $sent = 0
        $batchNum = 0
        while ($remaining -gt 0) {
            $batchNum++
            $take = [Math]::Min($BatchSize, $remaining)
            $lines = 1..$take | ForEach-Object { New-TestLine ($sent + $_) }
            $body = $lines -join "`n"
            $r = Invoke-RestMethod -Method POST -Uri $batchUrl -Body $body
            $sent += $take
            $remaining -= $take
            Write-Host "Batch $batchNum - added $take (total queued for $Group`: $($r.queued))"
        }
        Write-Host "Done - $sent messages queued. Enable Fetch-Webhook relay to drain the queue."
    }
    'loop' {
        Write-Host "Unlimited loop - Ctrl+C to stop. Delay ${DelayMs}ms between injects."
        $n = 0
        while ($true) {
            $n++
            $body = New-TestLine $n
            try {
                $r = Invoke-RestMethod -Method POST -Uri $injectUrl -Body $body
                Write-Host "[$n] queued -> $($r.queued) pending"
            }
            catch {
                Write-Host "Inject failed - is WinSpark still running?"
                throw
            }
            if ($DelayMs -gt 0) { Start-Sleep -Milliseconds $DelayMs }
        }
    }
}
