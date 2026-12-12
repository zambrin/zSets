<#
.SYNOPSIS
    Records one input-latency sample: an xperf DPC/ISR trace while you move the mouse in MouseTester.

.DESCRIPTION
    Starts a kernel trace with interrupt and DPC events, waits while you record polling in MouseTester, stops the
    trace and writes the xperf DPC/ISR report. Files go to C:\zsets-lab\bench\<UTC timestamp>_input_<Config>\:
    trace.etl, dpcisr.txt, conditions.txt (active power plan, HETEROPOLICY, ASPM, idle disable, which USB
    controller the mouse dongle is on). Save the MouseTester log into the same folder as mousetester.csv.
    Nothing on the system is changed apart from the temporary kernel trace session.

.PARAMETER Config
    Name of the configuration being measured, for example "asmedia-base" or "intel-hetero4".

.EXAMPLE
    .\input-latency.ps1 -Config intel-base
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Config,
    [ValidateRange(5, 120)][int]$Seconds = 20,
    [string]$Xperf = "C:\Program Files (x86)\Windows Kits\10\Windows Performance Toolkit\xperf.exe",
    [string]$Root = "C:\zsets-lab\bench"
)

$ErrorActionPreference = "Stop"

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this from an admin PowerShell: kernel tracing needs it."
}
if (-not (Test-Path $Xperf)) { throw "xperf not found at $Xperf (Windows Performance Toolkit)." }

$stamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd_HHmmss'Z'")
$dir = Join-Path $Root "${stamp}_input_$Config"
New-Item -ItemType Directory -Path $dir | Out-Null

function Get-PowerValue([string]$Subgroup, [string]$Setting) {
    $text = powercfg /qh SCHEME_CURRENT $Subgroup $Setting | Out-String
    $ac = [regex]::Match($text, "Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)")
    if ($ac.Success) { return [Convert]::ToInt32($ac.Groups[1].Value, 16) }
    return "n/a"
}

# Conditions: plan and the settings this test varies.
$lines = @()
$lines += "Config         $Config"
$lines += "UTC            $stamp"
$lines += "Plan           $((powercfg /getactivescheme) -join ' ')"
$lines += "HETEROPOLICY   $(Get-PowerValue 54533251-82be-4824-96c1-47b60b740d00 7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5)"
$lines += "ASPM           $(Get-PowerValue 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5)"
$lines += "IDLEDISABLE    $(Get-PowerValue 54533251-82be-4824-96c1-47b60b740d00 5d76a2ca-e8c0-402f-a133-2158492d58ad)"

# Which xHCI controller each mouse sits on (walk parents up to the PCI device).
foreach ($mouse in Get-PnpDevice -Class Mouse -PresentOnly -ErrorAction SilentlyContinue) {
    $id = $mouse.InstanceId
    $chain = @($mouse.FriendlyName)
    for ($i = 0; $i -lt 8 -and $id; $i++) {
        $parent = (Get-PnpDeviceProperty -InstanceId $id -KeyName DEVPKEY_Device_Parent -ErrorAction SilentlyContinue).Data
        if (-not $parent) { break }
        $chain += (Get-PnpDevice -InstanceId $parent -ErrorAction SilentlyContinue).FriendlyName
        if ($parent -like "PCI\*") { break }
        $id = $parent
    }
    $lines += "Mouse chain    $($chain -join ' -> ')"
}
$lines | Set-Content -Path (Join-Path $dir "conditions.txt") -Encoding utf8
$lines | ForEach-Object { Write-Host $_ }

$etl = Join-Path $dir "trace.etl"
& $Xperf -on PROC_THREAD+LOADER+INTERRUPT+DPC -BufferSize 1024 -MinBuffers 256 -MaxBuffers 1024 | Out-Null
try {
    Write-Host ""
    Write-Host "Tracing. In MouseTester: Collect, then hold the button and move the mouse in fast circles."
    Write-Host "Keep moving for about $Seconds s, then release, stop collecting and save the log as"
    Write-Host "  $dir\mousetester.csv"
    Read-Host "Press Enter here when you released the mouse"
}
finally {
    & $Xperf -d $etl | Out-Null
}

& $Xperf -i $etl -o (Join-Path $dir "dpcisr.txt") -a dpcisr | Out-Null
Write-Host "Done: $dir"
