<#
  zSets lab: capture the kernel interrupt steering ETW provider for N seconds and decode it (2026-12-15).
  Needs an elevated PowerShell. Records HETEROPOLICY, InterruptSteeringFlags and VBS state next to the trace.
  Usage: powershell -NoProfile -ExecutionPolicy Bypass -File C:\zsets-lab\tools\intsteer-capture.ps1 -Tag base -Seconds 30
#>
param([string]$Tag = 'run', [int]$Seconds = 30, [string]$Out = 'C:\zsets-lab\outputs')
$ErrorActionPreference = 'Continue'
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$dir = Join-Path $Out "intsteer-$Tag-$stamp"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
$info = Join-Path $dir 'conditions.txt'
"utc=$stamp tag=$Tag seconds=$Seconds" | Out-File -FilePath $info -Encoding ASCII
(powercfg /qh scheme_current sub_processor HETEROPOLICY) | Out-File -FilePath $info -Append -Encoding ASCII
$k = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\kernel' -ErrorAction SilentlyContinue
"InterruptSteeringFlags=" + $k.InterruptSteeringFlags | Out-File -FilePath $info -Append -Encoding ASCII
$dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction SilentlyContinue
"VBS=" + $dg.VirtualizationBasedSecurityStatus + " running=" + ($dg.SecurityServicesRunning -join ',') + " HypervisorPresent=" + (Get-CimInstance Win32_ComputerSystem).HypervisorPresent | Out-File -FilePath $info -Append -Encoding ASCII
$etl = Join-Path $dir 'intsteer.etl'
logman stop zsintsteer -ets 2>$null | Out-Null
logman start zsintsteer -p "{951b41ea-c830-44dc-a671-e2c9958809b8}" 0xFFFFFFFFFFFFFFFF 0xFF -o $etl -ets
Write-Host "Capturing $Seconds s... keep the video / game running"
Start-Sleep -Seconds $Seconds
logman stop zsintsteer -ets
tracerpt $etl -o (Join-Path $dir 'intsteer.xml') -of XML -y | Out-Null
Write-Host "Output: $dir"
