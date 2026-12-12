<#
irq-inventory.ps1 - READ-ONLY inventory of device interrupt settings and per-CPU interrupt/DPC load.

Changes nothing: it only reads the registry, PnP properties, powercfg and CIM performance counters.
Run in an elevated PowerShell (some Enum keys need admin to read).

Writes to C:\zsets-lab\outputs\irq-inventory-<Tag>-<UTC stamp>\
  devices.csv   one row per device that has "Device Parameters\Interrupt Management"
  cpu.csv       per logical processor: class (P/E), interrupts/s, DPCs/s, %DPC, %interrupt
  machine.txt   HETEROPOLICY of the active plan, Session Manager\kernel values, raw dumps
#>
param([int]$Seconds = 10, [string]$Tag = 'idle')
$ErrorActionPreference = 'Stop'

$stamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd_HHmmZ')
$out = "C:\zsets-lab\outputs\irq-inventory-$Tag-$stamp"
New-Item -ItemType Directory -Force $out | Out-Null

# --- CPU topology: efficiency class per logical processor (GetLogicalProcessorInformationEx, RelationProcessorCore)
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class Topo {
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool GetLogicalProcessorInformationEx(int rel, IntPtr buf, ref int len);
  // returns map: logical processor index (group 0) -> efficiency class
  public static Dictionary<int,int> EffClass() {
    var map = new Dictionary<int,int>(); int len = 0;
    GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
    IntPtr buf = Marshal.AllocHGlobal(len);
    try {
      if (!GetLogicalProcessorInformationEx(0, buf, ref len)) throw new System.ComponentModel.Win32Exception();
      int off = 0;
      while (off < len) {
        IntPtr p = IntPtr.Add(buf, off);
        int size = Marshal.ReadInt32(p, 4);
        byte eff = Marshal.ReadByte(p, 9);           // PROCESSOR_RELATIONSHIP.EfficiencyClass
        short groupCount = Marshal.ReadInt16(p, 30); // PROCESSOR_RELATIONSHIP.GroupCount
        for (int g = 0; g < groupCount; g++) {
          IntPtr ga = IntPtr.Add(p, 32 + g * 16);    // GROUP_AFFINITY { KAFFINITY Mask; WORD Group; WORD Reserved[3]; }
          long mask = Marshal.ReadInt64(ga, 0); short grp = Marshal.ReadInt16(ga, 8);
          if (grp != 0) continue;
          for (int i = 0; i < 64; i++) if (((mask >> i) & 1) == 1) map[i] = eff;
        }
        off += size;
      }
    } finally { Marshal.FreeHGlobal(buf); }
    return map;
  }
}
'@
$eff = [Topo]::EffClass()
$maxEff = ($eff.Values | Measure-Object -Maximum).Maximum
function ClassOf([int]$lp) { if ($eff[$lp] -eq $maxEff) { 'P' } else { 'E' } }

function ToMask($v) {
  if ($null -eq $v) { return $null }
  if ($v -is [byte[]]) { $b = New-Object byte[] 8; [Array]::Copy($v, $b, [Math]::Min(8, $v.Length)); return [BitConverter]::ToUInt64($b, 0) }
  return [uint64]$v
}
function MaskToText($m) {
  if ($null -eq $m) { return '' }
  $lps = @(); for ($i = 0; $i -lt 64; $i++) { if ((($m -shr $i) -band 1) -eq 1) { $lps += $i } }
  if ($lps.Count -eq 0) { return '(empty)' }
  $p = @($lps | Where-Object { (ClassOf $_) -eq 'P' }).Count; $e = $lps.Count - $p
  return ('0x{0:X} LP[{1}] ({2}P/{3}E)' -f $m, ($lps -join ','), $p, $e)
}
$policyNames = @{0='MachineDefault';1='AllCloseProcessors';2='OneCloseProcessor';3='AllProcessorsInMachine';4='SpecifiedProcessors';5='SpreadMessagesAcrossAllProcessors';6='AllProcessorsInMachineWhenSteered'}
$prioNames = @{0='Undefined';1='Low';2='Normal';3='High'}

# --- allocated IRQ / MSI vectors per device (negative = message signaled)
$irqByDev = @{}
foreach ($a in Get-CimInstance Win32_PnPAllocatedResource) {
  if ($a.Antecedent.CimSystemProperties.ClassName -ne 'Win32_IRQResource') { continue }
  $irq = [int64]$a.Antecedent.IRQNumber; if ($irq -ge 0x80000000) { $irq -= 0x100000000 }
  $id = $a.Dependent.DeviceID
  if (-not $irqByDev.ContainsKey($id)) { $irqByDev[$id] = New-Object System.Collections.ArrayList }
  [void]$irqByDev[$id].Add($irq)
}
$present = @{}; foreach ($d in Get-PnpDevice -PresentOnly) { $present[$d.InstanceId] = $d }

# --- devices
$rows = @()
$enum = 'HKLM:\SYSTEM\CurrentControlSet\Enum'
foreach ($inst in Get-ChildItem $enum -ErrorAction SilentlyContinue | Get-ChildItem -ErrorAction SilentlyContinue | Get-ChildItem -ErrorAction SilentlyContinue) {
  $im = Join-Path $inst.PSPath 'Device Parameters\Interrupt Management'
  if (-not (Test-Path $im)) { continue }
  $id = $inst.Name -replace '^HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Enum\\', ''
  if (-not $present.ContainsKey($id)) { continue }   # skip devices that are not present
  $p = $present[$id]
  $ap = Get-ItemProperty (Join-Path $im 'Affinity Policy') -ErrorAction SilentlyContinue
  $msi = Get-ItemProperty (Join-Path $im 'MessageSignaledInterruptProperties') -ErrorAction SilentlyContinue
  $tmp = Get-ItemProperty (Join-Path $im 'Affinity Policy - Temporal') -ErrorAction SilentlyContinue
  $ri = Get-ItemProperty (Join-Path $im 'Routing Info') -ErrorAction SilentlyContinue
  $support = $null; $msgMax = $null
  if ($id -like 'PCI\*') {
    try { $support = (Get-PnpDeviceProperty -InstanceId $id -KeyName '{3AB22E31-8264-4B4E-9AF5-A8D2D8E33E62} 14').Data } catch {}
    try { $msgMax = (Get-PnpDeviceProperty -InstanceId $id -KeyName '{3AB22E31-8264-4B4E-9AF5-A8D2D8E33E62} 15').Data } catch {}
  }
  $supText = if ($null -eq $support) { '' } else { (@(@{1='Line';2='MSI';4='MSI-X'}.GetEnumerator() | Where-Object { $support -band $_.Key } | Sort-Object Key | ForEach-Object Value) -join '+') }
  $pol = if ($ap -and $null -ne $ap.DevicePolicy) { [int]$ap.DevicePolicy } else { $null }
  $riText = ''
  if ($ri) { $riText = ($ri.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { if ($_.Value -is [byte[]]) { "$($_.Name)=" + (($_.Value | ForEach-Object { $_.ToString('x2') }) -join '') } else { "$($_.Name)=$($_.Value)" } }) -join '; ' }
  $irqs = if ($irqByDev.ContainsKey($id)) { @($irqByDev[$id]) } else { @() }
  $rows += [pscustomobject]@{
    Name               = $p.FriendlyName
    Class              = $p.Class
    Status             = $p.Status
    InterruptSupport   = $supText
    MsiMaxMessages     = $msgMax
    MSISupported       = if ($msi) { $msi.MSISupported } else { $null }
    MessageNumberLimit = if ($msi) { $msi.MessageNumberLimit } else { $null }
    AllocatedIrqs      = ($irqs -join ' ')
    Mode               = if ($irqs.Count -eq 0) { '' } elseif (@($irqs | Where-Object { $_ -lt 0 }).Count -gt 0) { "MSI x$(@($irqs | Where-Object { $_ -lt 0 }).Count)" } else { 'Line' }
    DevicePolicy       = if ($null -eq $pol) { '(none = 0 MachineDefault)' } else { "$pol $($policyNames[$pol])" }
    DevicePriority     = if ($ap -and $null -ne $ap.DevicePriority) { "$($ap.DevicePriority) $($prioNames[[int]$ap.DevicePriority])" } else { '' }
    AssignmentSetOverride = if ($ap) { MaskToText (ToMask $ap.AssignmentSetOverride) } else { '' }
    TemporalTargetSet  = if ($tmp) { MaskToText (ToMask $tmp.TargetSet) } else { '' }
    TemporalTargetGroup = if ($tmp) { $tmp.TargetGroup } else { $null }
    RoutingInfo        = $riText
    InstanceId         = $id
  }
}
$rows | Sort-Object Mode, Name | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $out 'devices.csv')

# --- machine-wide settings
$m = New-Object System.Collections.Generic.List[string]
$m.Add("Captured $stamp, tag $Tag")
$m.Add("Efficiency class per LP: " + (($eff.Keys | Sort-Object | ForEach-Object { "$_=$($eff[$_])" }) -join ' '))
$m.Add('--- powercfg HETEROPOLICY (active plan)')
$m.AddRange([string[]](powercfg /qh SCHEME_CURRENT SUB_PROCESSOR HETEROPOLICY 2>&1))
$m.Add('--- HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel')
$k = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\kernel' -ErrorAction SilentlyContinue
if ($k) { $k.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { $v = if ($_.Value -is [byte[]]) { ($_.Value | ForEach-Object { $_.ToString('x2') }) -join '' } else { $_.Value }; $m.Add("$($_.Name) = $v") } }
$m | Set-Content -Encoding UTF8 (Join-Path $out 'machine.txt')

# --- per-CPU interrupt / DPC load (CIM classes are not localized)
Write-Host "Sampling per-CPU interrupts/DPCs for $Seconds s (tag $Tag)..."
$acc = @{}
for ($s = 0; $s -lt $Seconds; $s++) {
  foreach ($c in Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation) {
    if ($c.Name -notmatch '^0,(\d+)$') { continue }
    $lp = [int]$Matches[1]
    if (-not $acc.ContainsKey($lp)) { $acc[$lp] = @{I=0.0;D=0.0;PD=0.0;PI=0.0;N=0} }
    $a = $acc[$lp]; $a.I += $c.InterruptsPersec; $a.D += $c.DPCsQueuedPersec; $a.PD += $c.PercentDPCTime; $a.PI += $c.PercentInterruptTime; $a.N++
  }
  Start-Sleep -Seconds 1
}
$cpu = $acc.Keys | Sort-Object | ForEach-Object {
  $a = $acc[$_]
  [pscustomobject]@{ LP = $_; Class = (ClassOf $_); InterruptsPerSec = [math]::Round($a.I / $a.N); DpcsQueuedPerSec = [math]::Round($a.D / $a.N); PctDpc = [math]::Round($a.PD / $a.N, 2); PctInterrupt = [math]::Round($a.PI / $a.N, 2) }
}
$cpu | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $out 'cpu.csv')

# --- console summary
Write-Host "`n=== Devices with interrupt settings ($($rows.Count)) ==="
$rows | Sort-Object Mode, Name | Format-Table -AutoSize Name, Mode, InterruptSupport, MSISupported, MessageNumberLimit, DevicePolicy, AssignmentSetOverride, TemporalTargetSet | Out-String -Width 400 | Write-Host
Write-Host "=== Per-CPU (average of $Seconds s) ==="
$cpu | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
foreach ($cl in 'P', 'E') {
  $g = @($cpu | Where-Object Class -eq $cl)
  Write-Host ('{0}: interrupts/s {1}, DPCs/s {2}, %DPC sum {3}' -f $cl, ($g | Measure-Object InterruptsPerSec -Sum).Sum, ($g | Measure-Object DpcsQueuedPerSec -Sum).Sum, [math]::Round(($g | Measure-Object PctDpc -Sum).Sum, 2))
}
Write-Host "`nSaved to $out"
