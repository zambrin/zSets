<#
  zSets lab: capture kernel ISR and DPC events for N seconds (NT Kernel Logger) to see which CPU runs which
  interrupt vector / MSI message (2026-12-15). Elevated PowerShell. Keep it short: the trace grows fast.
  Usage: powershell -NoProfile -ExecutionPolicy Bypass -File C:\zsets-lab\tools\isr-capture.ps1 -Tag gpu-msg9-cs2 -Seconds 5
#>
param([string]$Tag = 'run', [int]$Seconds = 5, [string]$Out = 'C:\zsets-lab\outputs')
$ErrorActionPreference = 'Continue'
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$dir = Join-Path $Out "isr-$Tag-$stamp"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
$info = Join-Path $dir 'conditions.txt'
"utc=$stamp tag=$Tag seconds=$Seconds" | Out-File -FilePath $info -Encoding ASCII
(powercfg /qh scheme_current sub_processor HETEROPOLICY) | Out-File -FilePath $info -Append -Encoding ASCII
$k = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\kernel' -ErrorAction SilentlyContinue
"InterruptSteeringFlags=" + $k.InterruptSteeringFlags | Out-File -FilePath $info -Append -Encoding ASCII
$etl = Join-Path $dir 'isr.etl'
logman stop "NT Kernel Logger" -ets 2>$null | Out-Null
logman start "NT Kernel Logger" -p "Windows Kernel Trace" "(isr,dpc,img)" -o $etl -bs 1024 -nb 64 256 -ets
Write-Host "Capturing $Seconds s... keep the game running"
Start-Sleep -Seconds $Seconds
logman stop "NT Kernel Logger" -ets
tracerpt $etl -o (Join-Path $dir 'isr.csv') -of CSV -y | Out-Null
Write-Host "Output: $dir"
