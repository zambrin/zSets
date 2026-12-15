<#
.SYNOPSIS
  Probe the undocumented per-interrupt CPU set API (zSets research, 2026-12-15).

.DESCRIPTION
  -Mode Query (default, read-only):
    * lists devices with interrupts (WMI Win32_PnPAllocatedResource -> IRQ number)
    * NtQuerySystemInformation(0xAD SystemAffinitizedInterruptProcessorInformation)
    * NtQuerySystemInformationEx(0xB4 SystemInterruptSteeringInformation) per IRQ
  -Mode Set -Gsiv <n> -Mask <hex> (CHANGES the system until reboot or -Mask of the old value):
    * NtSetSystemInformation(0xAA SystemInterruptCpuSetsInformation) {Gsiv, Group, CpuSets}
    * samples \Processor(*)\Interrupts/sec and % DPC Time for -Seconds before and after
  Needs an elevated PowerShell (SeIncreaseBasePriorityPrivilege). ASCII only (PS 5.1).
#>
param(
  [ValidateSet('Query','Set')][string]$Mode = 'Query',
  [string]$Gsiv = '',
  [string]$Mask = '',
  [int]$Group = 0,
  [int]$Seconds = 10,
  [string]$Out = 'C:\zsets-lab\outputs'
)
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ZsInt {
  [DllImport("ntdll.dll")] public static extern int RtlAdjustPrivilege(int p, bool en, bool thread, out bool was);
  [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int c, IntPtr buf, int len, out int ret);
  [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformationEx(int c, IntPtr inBuf, int inLen, IntPtr buf, int len, out int ret);
  [DllImport("ntdll.dll")] public static extern int NtSetSystemInformation(int c, IntPtr buf, int len);

  public static int EnableIncBasePriority() { bool was; return RtlAdjustPrivilege(14, true, false, out was); }

  // KAFFINITY_EX: USHORT Count, USHORT Size, ULONG Reserved, ULONG_PTR Bitmap[32]
  public static string Affinitized(out int status) {
    int len = 8 + 8 * 32; IntPtr b = Marshal.AllocHGlobal(len);
    try {
      for (int i = 0; i < len; i++) Marshal.WriteByte(b, i, 0);
      int ret; status = NtQuerySystemInformation(0xAD, b, len, out ret);
      if (status != 0) return "";
      int count = Marshal.ReadInt16(b, 0);
      string s = "";
      for (int i = 0; i < count && i < 32; i++) s += (i > 0 ? "," : "") + "g" + i + "=0x" + Marshal.ReadInt64(b, 8 + 8 * i).ToString("X");
      return s;
    } finally { Marshal.FreeHGlobal(b); }
  }

  // SYSTEM_INTERRUPT_STEERING_INFORMATION_INPUT (24 bytes):
  //   0 ULONG Gsiv; 4 UCHAR ControllerInterrupt; 5 UCHAR EdgeInterrupt; 6 UCHAR IsPrimaryInterrupt;
  //   8 GROUP_AFFINITY { KAFFINITY Mask; USHORT Group; USHORT Reserved[3] }
  public static int SteeringQuery(uint gsiv, byte controller, byte edge, byte primary, ulong mask, ushort group, out uint output) {
    IntPtr i = Marshal.AllocHGlobal(24), o = Marshal.AllocHGlobal(4);
    try {
      for (int k = 0; k < 24; k++) Marshal.WriteByte(i, k, 0);
      Marshal.WriteInt32(i, 0, unchecked((int)gsiv));
      Marshal.WriteByte(i, 4, controller); Marshal.WriteByte(i, 5, edge); Marshal.WriteByte(i, 6, primary);
      Marshal.WriteInt64(i, 8, unchecked((long)mask)); Marshal.WriteInt16(i, 16, unchecked((short)group));
      Marshal.WriteInt32(o, 0, 0);
      int ret; int st = NtQuerySystemInformationEx(0xB4, i, 24, o, 4, out ret);
      output = unchecked((uint)Marshal.ReadInt32(o, 0));
      return st;
    } finally { Marshal.FreeHGlobal(i); Marshal.FreeHGlobal(o); }
  }

  // SYSTEM_INTERRUPT_CPU_SET_INFORMATION (16 bytes): 0 ULONG Gsiv; 4 USHORT Group; 8 ULONGLONG CpuSets
  public static int SetInterruptCpuSets(uint gsiv, ushort group, ulong cpuSets) {
    IntPtr b = Marshal.AllocHGlobal(16);
    try {
      for (int k = 0; k < 16; k++) Marshal.WriteByte(b, k, 0);
      Marshal.WriteInt32(b, 0, unchecked((int)gsiv)); Marshal.WriteInt16(b, 4, unchecked((short)group));
      Marshal.WriteInt64(b, 8, unchecked((long)cpuSets));
      return NtSetSystemInformation(0xAA, b, 16);
    } finally { Marshal.FreeHGlobal(b); }
  }
}
'@

function Hex([int]$st) { '0x{0:X8}' -f $st }
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$dir = Join-Path $Out "intcpuset-$Mode-$stamp"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$log = Join-Path $dir 'probe.txt'
function Log($s) { Write-Host $s; Add-Content -Path $log -Value $s -Encoding ASCII }

$lp = [Environment]::ProcessorCount
$allMask = if ($lp -ge 64) { [UInt64]::MaxValue } else { ([UInt64]1 -shl $lp) - 1 }
Log "zSets intcpuset-probe mode=$Mode lp=$lp os=$([Environment]::OSVersion.VersionString) utc=$stamp"
Log ("RtlAdjustPrivilege(SeIncreaseBasePriority) = " + (Hex ([ZsInt]::EnableIncBasePriority())))

function Sample([string]$tag) {
  $c = Get-Counter -Counter '\Processor(*)\Interrupts/sec','\Processor(*)\% DPC Time','\Processor(*)\% Interrupt Time' -SampleInterval $Seconds -MaxSamples 1
  $rows = $c.CounterSamples | Where-Object { $_.InstanceName -ne '_total' } | ForEach-Object {
    [pscustomobject]@{ tag=$tag; cpu=[int]$_.InstanceName; counter=($_.Path -split '\\')[-1]; value=[math]::Round($_.CookedValue,1) } }
  $rows | Export-Csv -NoTypeInformation -Append -Path (Join-Path $dir 'cpu.csv')
  $int = $rows | Where-Object counter -eq 'interrupts/sec' | Sort-Object cpu
  Log ("[$tag] interrupts/sec per LP: " + (($int | ForEach-Object { "$($_.cpu)=$($_.value)" }) -join ' '))
}

if ($Mode -eq 'Query') {
  $st = 0; $aff = [ZsInt]::Affinitized([ref]$st)
  Log ("SystemAffinitizedInterruptProcessorInformation(0xAD) status=" + (Hex $st) + " " + $aff)

  $res = Get-CimInstance Win32_PnPAllocatedResource
  $rows = foreach ($r in $res) {
    if ($r.Antecedent.CimClass.CimClassName -ne 'Win32_IRQResource') { continue }
    $dev = Get-CimInstance -ClassName Win32_PnPEntity -Filter ("DeviceID='" + ($r.Dependent.DeviceID -replace '\\','\\') + "'")
    $raw = [int64]$r.Antecedent.IRQNumber
    $u = [uint32]($raw -band 0xFFFFFFFF)
    $results = @()
    foreach ($ctl in 0,1) { foreach ($edge in 0,1) {
      $o = [uint32]0
      $s = [ZsInt]::SteeringQuery($u, [byte]$ctl, [byte]$edge, [byte]1, $allMask, [uint16]0, [ref]$o)
      $results += ("c{0}e{1}:{2}/{3}" -f $ctl, $edge, (Hex $s), $o)
    } }
    [pscustomobject]@{ irq=$raw; irqU32=('0x{0:X8}' -f $u); device=$dev.Name; id=$r.Dependent.DeviceID; steering=($results -join ' ') }
  }
  $rows | Sort-Object irq | Export-Csv -NoTypeInformation -Path (Join-Path $dir 'irqs.csv')
  $rows | Sort-Object irq | ForEach-Object { Log ("irq={0} ({1}) {2} | {3}" -f $_.irq, $_.irqU32, $_.device, $_.steering) }
  Sample 'idle'
}
else {
  if (-not $Gsiv) { throw 'Give -Gsiv (the irq or irqU32 value from a Query run)' }
  if (-not $Mask) { throw 'Give -Mask, a hex mask of logical processors, e.g. 0x3 for LP0-1' }
  $g = if ($Gsiv -match '^0x') { [Convert]::ToInt64($Gsiv.Substring(2), 16) } else { [int64]$Gsiv }
  $u = [uint32]($g -band 0xFFFFFFFF)
  $m = [Convert]::ToUInt64(($Mask -replace '^0x',''), 16)
  Sample 'before'
  $st = [ZsInt]::SetInterruptCpuSets($u, [uint16]$Group, $m)
  Log ("NtSetSystemInformation(0xAA) gsiv=0x{0:X8} group={1} cpusets=0x{2:X} status={3}" -f $u, $Group, $m, (Hex $st))
  Sample 'after'
}
Log "Output: $dir"
