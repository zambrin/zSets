<#
.SYNOPSIS
    Records CS2 benchmark-map runs with PresentMon and prints a quick summary.

.DESCRIPTION
    For each run: waits for you to start the "CS2 FPS BENCHMARK" Workshop map, records frames with PresentMon,
    asks you to paste the map's console result, and prints average FPS, 1% low and p99 frame time.
    Files go to C:\zsets-lab\bench\<UTC timestamp>_cs2_<Config>\ together with a conditions.txt that records the
    Windows build, power plan, VBS state and PresentMon version. Nothing on the system is changed.

    See docs/runbooks/baseline-cs2-presentmon.md.

.PARAMETER Config
    Name of the configuration being measured, for example "stock" or "inverse".

.EXAMPLE
    .\bench-cs2.ps1 -Config stock -Runs 3
#>
[CmdletBinding()]
param(
    [string]$Config = "stock",
    [ValidateRange(1, 20)][int]$Runs = 3,
    [ValidateRange(10, 600)][int]$Seconds = 60,
    [ValidateRange(0, 60)][int]$Delay = 5,
    [string]$PresentMon = "C:\zsets-lab\tools\PresentMon.exe",
    [string]$Root = "C:\zsets-lab\bench"
)

$ErrorActionPreference = "Stop"

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this from an admin PowerShell: PresentMon needs it to read ETW events."
}
if (-not (Test-Path $PresentMon)) {
    throw "PresentMon not found at $PresentMon."
}

$stamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd_HHmm'Z'")
$dir = Join-Path $Root "${stamp}_cs2_$Config"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

function Get-Summary([string]$csv) {
    # PresentMon 2.x (--v2_metrics) writes FrameTime in ms; 1.x wrote MsBetweenPresents.
    $rows = Import-Csv $csv | Where-Object { $_.Application -eq "cs2.exe" }
    $column = if ($rows -and $rows[0].PSObject.Properties.Name -contains "FrameTime") { "FrameTime" } else { "MsBetweenPresents" }
    $frames = $rows | Where-Object { $_.$column -and $_.$column -ne "NA" } |
        ForEach-Object { [double]::Parse($_.$column, [Globalization.CultureInfo]::InvariantCulture) } |
        Where-Object { $_ -gt 0 }
    if (-not $frames) { return $null }
    $sorted = $frames | Sort-Object
    $count = $sorted.Count
    $avgMs = ($sorted | Measure-Object -Average).Average
    $worst = $sorted | Select-Object -Last ([Math]::Max(1, [int][Math]::Floor($count * 0.01)))
    $p99 = $sorted[[Math]::Min($count - 1, [int][Math]::Ceiling($count * 0.99) - 1)]
    [pscustomobject]@{
        Frames     = $count
        AvgFps     = [Math]::Round(1000 / $avgMs, 1)
        Low1Fps    = [Math]::Round(1000 / ($worst | Measure-Object -Average).Average, 1)
        P99Ms      = [Math]::Round($p99, 2)
    }
}

# Record the conditions once per session.
$vbs = "unknown"
try {
    $dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard
    switch ($dg.VirtualizationBasedSecurityStatus) {
        0 { $vbs = "off" }
        1 { $vbs = "enabled, not running" }
        2 { $vbs = "running" }
    }
} catch {
    Write-Warning "Could not read the VBS state: $_"
}
$os = Get-CimInstance Win32_OperatingSystem
@(
    "config:        $Config"
    "started (UTC): $stamp"
    "windows:       $($os.Caption) $($os.Version) build $($os.BuildNumber)"
    "power plan:    $((powercfg /getactivescheme) -join ' ')"
    "VBS:           $vbs"
    "PresentMon:    $(@((Get-Item $PresentMon).VersionInfo.ProductVersion, "sha256 $((Get-FileHash $PresentMon).Hash.Substring(0, 12))" | Where-Object { $_ })[0])"
    "map version:   (fill in the Workshop 'Updated' date)"
    "settings:      (fill in resolution, preset, Reflex, fps_max)"
) | Set-Content -Encoding utf8 (Join-Path $dir "conditions.txt")

$results = @()
for ($run = 1; $run -le $Runs; $run++) {
    Write-Host ""
    Write-Host "Run $run of $Runs ($Config)" -ForegroundColor Cyan
    Write-Host "Start the CS2 FPS BENCHMARK map. Press Enter as soon as it has loaded."
    [void](Read-Host)
    if (-not (Get-Process cs2 -ErrorAction SilentlyContinue)) {
        throw "cs2.exe is not running."
    }

    $csv = Join-Path $dir "run$run.csv"
    Write-Host "Recording $Seconds s after a $Delay s delay..."
    & $PresentMon --process_name cs2.exe --output_file $csv --delay $Delay --timed $Seconds `
        --terminate_after_timed --v2_metrics --no_console_stats --stop_existing_session | Out-Null

    Write-Host "When the map ends, open the console and paste the result line (average FPS / P1), then Enter:"
    $consoleResult = Read-Host
    Set-Content -Encoding utf8 -Path (Join-Path $dir "run$run.txt") -Value $consoleResult

    $summary = Get-Summary $csv
    if ($summary) {
        $summary | Add-Member Run $run -PassThru | Format-Table Run, Frames, AvgFps, Low1Fps, P99Ms -AutoSize | Out-Host
        $results += $summary
    } else {
        Write-Warning "No cs2.exe frames in $csv."
    }

    if ($run -lt $Runs) {
        Write-Host "Back to the main menu and wait 30 s before the next run."
    }
}

$results | Export-Csv -NoTypeInformation -Encoding utf8 (Join-Path $dir "summary.csv")
Write-Host ""
Write-Host "Done. Files in $dir" -ForegroundColor Green
Write-Host "Zip that folder and send it in the chat."
