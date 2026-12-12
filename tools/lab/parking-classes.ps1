<#
  parking-classes.ps1 - does HETEROPOLICY 4 still honour the per-class parking minimums?
  Works on a TEMPORARY copy of the active plan: the original plan is reactivated and the copy deleted at the end,
  even on error or Ctrl+C. Read-only otherwise (CIM perf counters, no handles to processes).
  Run in an elevated PowerShell, idle (-Tag idle) or with a game open (-Tag cs2menu). Takes about 3 minutes.
  Class 0 = E-cores (CPMINCORES), class 1 = P-cores (CPMINCORES1). LP 0-15 = P, 16-27 = E on the 14700K.
#>
param([int]$Seconds = 20, [int]$FirstE = 16, [string]$Tag = 'idle')
$ErrorActionPreference = 'Stop'
$stamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd_HHmmZ')
$out = "C:\zsets-lab\outputs\parking-classes-$Tag-$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
$guid = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}'
$orig = ([regex]$guid).Match((powercfg /getactivescheme)).Value
$tmp  = ([regex]$guid).Match((powercfg /duplicatescheme $orig)).Value
powercfg /changename $tmp 'zSets parking test' | Out-Null
$SUB='54533251-82be-4824-96c1-47b60b740d00'; $HET='7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5'
$MINE='0cc5b647-c1df-4637-891a-dec35c318583'; $MINP='0cc5b647-c1df-4637-891a-dec35c318584'
$cases = @(
  @{ Name = 'pol0  E0   P0';   H = 0; E = 0;   P = 0 },
  @{ Name = 'pol0  E100 P0';   H = 0; E = 100; P = 0 },
  @{ Name = 'pol0  E0   P100'; H = 0; E = 0;   P = 100 },
  @{ Name = 'pol4  E0   P0';   H = 4; E = 0;   P = 0 },
  @{ Name = 'pol4  E100 P0';   H = 4; E = 100; P = 0 },
  @{ Name = 'pol4  E0   P100'; H = 4; E = 0;   P = 100 }
)
$raw = New-Object System.Collections.Generic.List[object]
$summary = New-Object System.Collections.Generic.List[object]
try {
  foreach ($c in $cases) {
    powercfg /setacvalueindex $tmp $SUB $HET $c.H
    powercfg /setacvalueindex $tmp $SUB $MINE $c.E
    powercfg /setacvalueindex $tmp $SUB $MINP $c.P
    powercfg /setactive $tmp
    Write-Host "== $($c.Name): settling 5 s, sampling $Seconds s"
    Start-Sleep -Seconds 5
    $acc = @{ Pp = 0.0; Ep = 0.0; Pdpc = 0.0; Edpc = 0.0; C0dpc = 0.0; Pint = 0.0; Eint = 0.0; n = 0 }
    for ($i = 0; $i -lt $Seconds; $i++) {
      Start-Sleep -Seconds 1
      $rows = Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation |
              Where-Object { $_.Name -match '^\d+,\d+$' }
      foreach ($r in $rows) {
        $lp = [int]($r.Name.Split(',')[1])
        $isE = $lp -ge $FirstE
        $raw.Add([pscustomobject]@{ Case = $c.Name; Sample = $i; LP = $lp; Class = $(if ($isE) {'E'} else {'P'});
          Parked = [int]$r.ParkingStatus; DpcPct = [double]$r.PercentDPCTime; IntPerSec = [double]$r.InterruptsPersec })
        if ($isE) { $acc.Ep += [int]$r.ParkingStatus; $acc.Edpc += $r.PercentDPCTime; $acc.Eint += $r.InterruptsPersec }
        else      { $acc.Pp += [int]$r.ParkingStatus; $acc.Pdpc += $r.PercentDPCTime; $acc.Pint += $r.InterruptsPersec }
        if ($lp -eq 0) { $acc.C0dpc += $r.PercentDPCTime }
      }
      $acc.n++
    }
    $n = [double]$acc.n
    $summary.Add([pscustomobject]@{
      Case = $c.Name
      'P parked (of 16)' = [Math]::Round($acc.Pp / $n, 1)
      'E parked (of 12)' = [Math]::Round($acc.Ep / $n, 1)
      'DPC% sum P' = [Math]::Round($acc.Pdpc / $n, 2)
      'DPC% sum E' = [Math]::Round($acc.Edpc / $n, 2)
      'DPC% CPU0'  = [Math]::Round($acc.C0dpc / $n, 2)
      'Int/s P'    = [Math]::Round($acc.Pint / $n, 0)
      'Int/s E'    = [Math]::Round($acc.Eint / $n, 0)
    })
  }
}
finally {
  powercfg /setactive $orig
  powercfg /delete $tmp
  Write-Host "Original plan $orig reactivated, temporary plan deleted."
}
$raw | Export-Csv "$out\raw.csv" -NoTypeInformation
$summary | Export-Csv "$out\summary.csv" -NoTypeInformation
$summary | Format-Table -AutoSize | Out-String -Width 200 | Tee-Object "$out\summary.txt"
Write-Host "Saved to $out"
