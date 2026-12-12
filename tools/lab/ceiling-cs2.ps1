<#
.SYNOPSIS
    Measures how much of the P-cores is used by anything other than CS2 while the benchmark map runs.

.DESCRIPTION
    Isolation (moving everything that is not the game off the game's cores) can only win back the CPU time that other
    work spends on those cores. This script estimates that ceiling, read-only, from the Windows performance counters
    (through CIM classes, whose names are the same on every Windows language):

      - busy time of the P-core logical processors, in "logical processors" (1.0 = one fully busy logical processor);
      - CPU time of cs2.exe;
      - other work on the P-cores = P-core busy - cs2 (valid when cs2 is confined to the P-cores, for example with
        the cs2-game profile applied);
      - interrupt and DPC time per logical processor, P-cores vs E-cores;
      - context switches per second, system-wide and for cs2's threads;
      - average effective clock of the busy P-cores (% Processor Performance x base clock), to see whether parking or
        EPP changes the turbo bin the game gets.

    Samples go to C:\zsets-lab\bench\<UTC timestamp>_ceiling_<Config>\samples.csv with a summary.txt.
    Nothing on the system is changed.

.PARAMETER Config
    Name of the configuration being measured, for example "cs2-game" or "cs2-game-power-hetero4".

.PARAMETER PCores
    Logical processor indexes of the P-cores. On the lab i7-14700K they are 0-15.

.EXAMPLE
    .\ceiling-cs2.ps1 -Config cs2-game -Seconds 60
#>
[CmdletBinding()]
param(
    [string]$Config = "cs2-game",
    [ValidateRange(10, 600)][int]$Seconds = 60,
    [ValidateRange(1, 10)][int]$Interval = 2,
    [int[]]$PCores = (0..15),
    [string]$Process = "cs2",
    [string]$Root = "C:\zsets-lab\bench"
)

$ErrorActionPreference = "Stop"
$inv = [Globalization.CultureInfo]::InvariantCulture

if (-not (Get-Process -Name $Process -ErrorAction SilentlyContinue)) {
    throw "$Process.exe is not running. Start CS2 and the benchmark map first."
}

$stamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd_HHmm'Z'")
$dir = Join-Path $Root "${stamp}_ceiling_$Config"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$logical = [Environment]::ProcessorCount
$eCores = (0..($logical - 1)) | Where-Object { $PCores -notcontains $_ }

Write-Host "Recording $Seconds s every $Interval s into $dir. Start the benchmark map run now."
$samples = New-Object System.Collections.Generic.List[object]
$end = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $end) {
    Start-Sleep -Seconds $Interval
    $cpus = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor | Where-Object { $_.Name -ne "_Total" }
    $proc = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name = '$Process'"
    $sys = Get-CimInstance Win32_PerfFormattedData_PerfOS_System
    $threads = Get-CimInstance Win32_PerfFormattedData_PerfProc_Thread -Filter "Name LIKE '$Process/%'"
    $perf = Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation |
        Where-Object { $_.Name -match '^\d+,(\d+)$' } |
        ForEach-Object { [pscustomobject]@{ Index = [int]($_.Name -split ',')[1]; Mhz = [double]$_.ProcessorFrequency * [double]$_.PercentProcessorPerformance / 100; Busy = [double]$_.PercentProcessorTime } }
    $pPerf = $perf | Where-Object { $PCores -contains $_.Index -and $_.Busy -ge 50 }

    $byIndex = @{}
    foreach ($c in $cpus) { $byIndex[[int]$c.Name] = $c }
    $sum = { param($set, $prop) ($set | ForEach-Object { [double]$byIndex[$_].$prop } | Measure-Object -Sum).Sum / 100 }

    $pBusy = & $sum $PCores "PercentProcessorTime"
    $gameBusy = if ($proc) { ([double]($proc | Measure-Object -Property PercentProcessorTime -Sum).Sum) / 100 } else { 0 }
    $samples.Add([pscustomobject]@{
        Time            = (Get-Date).ToUniversalTime().ToString("HH:mm:ss")
        PBusy           = [Math]::Round($pBusy, 3)
        GameBusy        = [Math]::Round($gameBusy, 3)
        OtherOnP        = [Math]::Round([Math]::Max(0.0, $pBusy - $gameBusy), 3)
        EBusy           = [Math]::Round((& $sum $eCores "PercentProcessorTime"), 3)
        PInterrupt      = [Math]::Round((& $sum $PCores "PercentInterruptTime"), 3)
        PDpc            = [Math]::Round((& $sum $PCores "PercentDPCTime"), 3)
        EInterrupt      = [Math]::Round((& $sum $eCores "PercentInterruptTime"), 3)
        EDpc            = [Math]::Round((& $sum $eCores "PercentDPCTime"), 3)
        Cpu0Interrupt   = [double]$byIndex[0].PercentInterruptTime
        Cpu0Dpc         = [double]$byIndex[0].PercentDPCTime
        CtxSwitchSys    = [double]$sys.ContextSwitchesPersec
        CtxSwitchGame   = [double]($threads | Measure-Object -Property ContextSwitchesPersec -Sum).Sum
        GameThreads     = @($threads).Count
        PBusyCores      = @($pPerf).Count
        PBusyMhz        = if ($pPerf) { [Math]::Round(($pPerf | Measure-Object -Property Mhz -Average).Average, 0) } else { 0 }
    })
    Write-Host -NoNewline "."
}
Write-Host ""

$csv = Join-Path $dir "samples.csv"
$samples | Export-Csv -NoTypeInformation -Path $csv

$avg = { param($prop) [Math]::Round(($samples | Measure-Object -Property $prop -Average).Average, 3) }
$pCount = $PCores.Count
$other = & $avg "OtherOnP"
$summary = @(
    "Config: $Config",
    "Samples: $($samples.Count) x $Interval s",
    "P-cores: $($PCores -join ',') ($pCount logical)",
    "",
    "Average busy, in logical processors (1.0 = one fully busy logical processor):",
    ("  P-cores total     {0}" -f (& $avg "PBusy")),
    ("  cs2.exe           {0}" -f (& $avg "GameBusy")),
    ("  other on P-cores  {0}  = {1:N1}% of the P-cores  <- isolation ceiling (only valid if cs2 is confined to P)" -f $other, (100 * $other / $pCount)),
    ("  E-cores total     {0}" -f (& $avg "EBusy")),
    "",
    "Interrupt + DPC time, in logical processors:",
    ("  P-cores  interrupt {0}  DPC {1}" -f (& $avg "PInterrupt"), (& $avg "PDpc")),
    ("  E-cores  interrupt {0}  DPC {1}" -f (& $avg "EInterrupt"), (& $avg "EDpc")),
    ("  CPU 0    interrupt {0}%  DPC {1}%" -f (& $avg "Cpu0Interrupt"), (& $avg "Cpu0Dpc")),
    "",
    ("P-cores over 50% busy: {0} on average, effective clock {1:N0} MHz" -f (& $avg "PBusyCores"), (& $avg "PBusyMhz")),
    ("Context switches/s: system {0:N0}, cs2 threads {1:N0} ({2:N0} threads)" -f (& $avg "CtxSwitchSys"), (& $avg "CtxSwitchGame"), (& $avg "GameThreads"))
)
$summary | Set-Content -Encoding UTF8 -Path (Join-Path $dir "summary.txt")
$summary | ForEach-Object { Write-Host $_ }
