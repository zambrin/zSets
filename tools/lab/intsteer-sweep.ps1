<#
intsteer-sweep.ps1 - idle sweep of the hidden interrupt steering mode (SUB_INTSTEER\MODE) under HETEROPOLICY 0 and 4.

Changes the AC value of two settings on the ACTIVE plan for a few minutes and puts the original values back at the end
(also on error or Ctrl+C). For each combination it runs irq-inventory.ps1 (read-only) and writes a summary.
Output: C:\zsets-lab\outputs\intsteer-sweep-<UTC stamp>\summary.csv plus one irq-inventory folder per run.
#>
param([int[]]$Modes = @(0, 1, 3, 4), [int[]]$Policies = @(0, 4), [int]$Seconds = 10, [int]$Settle = 5)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$SUB_PROC = '54533251-82be-4824-96c1-47b60b740d00'; $HETERO = '7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5'
$SUB_STEER = '48672f38-7a9a-4bb2-8bf8-3d85be19de4e'; $MODE = '2bfc24f9-5ea2-4801-8213-3dbae01aa39d'

function Get-AcIndex($sub, $setting) {
  $line = powercfg /qh SCHEME_CURRENT $sub $setting | Select-String 'Current AC Power Setting Index: 0x([0-9a-fA-F]+)'
  if (-not $line) { throw "Cannot read $sub/$setting" }
  return [Convert]::ToInt32($line.Matches[0].Groups[1].Value, 16)
}
function Set-AcIndex($sub, $setting, [int]$value) {
  powercfg /setacvalueindex SCHEME_CURRENT $sub $setting $value | Out-Null
  powercfg /setactive SCHEME_CURRENT | Out-Null
}

$stamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd_HHmmZ')
$out = "C:\zsets-lab\outputs\intsteer-sweep-$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
$origHetero = Get-AcIndex $SUB_PROC $HETERO
$origMode = Get-AcIndex $SUB_STEER $MODE
"original HETEROPOLICY AC=$origHetero, MODE AC=$origMode" | Tee-Object (Join-Path $out 'log.txt')

$summary = @()
try {
  foreach ($pol in $Policies) {
    foreach ($m in $Modes) {
      Set-AcIndex $SUB_PROC $HETERO $pol
      Set-AcIndex $SUB_STEER $MODE $m
      Start-Sleep -Seconds $Settle
      $tag = "pol$pol-mode$m"
      & (Join-Path $here 'irq-inventory.ps1') -Seconds $Seconds -Tag $tag | Out-Null
      $dir = Get-ChildItem 'C:\zsets-lab\outputs' -Directory -Filter "irq-inventory-$tag-*" | Sort-Object LastWriteTime | Select-Object -Last 1
      Move-Item $dir.FullName (Join-Path $out $dir.Name)
      $cpu = Import-Csv (Join-Path (Join-Path $out $dir.Name) 'cpu.csv')
      $sum = { param($cls, $col) [math]::Round((($cpu | Where-Object Class -eq $cls | ForEach-Object { [double]$_.$col }) | Measure-Object -Sum).Sum, 1) }
      $lp0 = $cpu | Where-Object LP -eq '0'
      $row = [pscustomobject]@{
        Policy = $pol; Mode = $m
        P_IntPerSec = & $sum 'P' 'InterruptsPerSec'; E_IntPerSec = & $sum 'E' 'InterruptsPerSec'
        P_DpcPerSec = & $sum 'P' 'DpcsQueuedPerSec'; E_DpcPerSec = & $sum 'E' 'DpcsQueuedPerSec'
        P_PctIntDpc = [math]::Round((& $sum 'P' 'PctInterrupt') + (& $sum 'P' 'PctDpc'), 1)
        E_PctIntDpc = [math]::Round((& $sum 'E' 'PctInterrupt') + (& $sum 'E' 'PctDpc'), 1)
        LP0_IntPerSec = $lp0.InterruptsPerSec; LP0_PctIntDpc = [math]::Round([double]$lp0.PctInterrupt + [double]$lp0.PctDpc, 1)
        TopLPs = (($cpu | Sort-Object { [double]$_.InterruptsPerSec } -Descending | Select-Object -First 4 | ForEach-Object { "$($_.LP)$($_.Class):$($_.InterruptsPerSec)" }) -join ' ')
      }
      $summary += $row
      $row | Format-List | Out-String | Tee-Object -Append (Join-Path $out 'log.txt')
    }
  }
}
finally {
  Set-AcIndex $SUB_PROC $HETERO $origHetero
  Set-AcIndex $SUB_STEER $MODE $origMode
  "restored HETEROPOLICY AC=$(Get-AcIndex $SUB_PROC $HETERO), MODE AC=$(Get-AcIndex $SUB_STEER $MODE)" | Tee-Object -Append (Join-Path $out 'log.txt')
  $summary | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $out 'summary.csv')
}
$summary | Format-Table -AutoSize | Out-String -Width 300
"Saved to $out"
