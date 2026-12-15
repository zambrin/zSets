<#
  zSets lab: read-only view of how the hypervisor sits under interrupt routing (2026-12-15).
  * NtQuerySystemInformation(0x9F SystemHypervisorDetailInformation): Hyper-V CPUID leaves as seen by Windows
  * Win32_DeviceGuard (VBS / HVCI state)
  * ETW providers whose name mentions Hyper-V or Interrupt, and their events with Interrupt/Retarget/Steer in the name
  Changes nothing. ASCII only (PS 5.1).
#>
param([string]$Out = 'C:\zsets-lab\outputs')
$ErrorActionPreference = 'Continue'
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class ZsHv {
  [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int c, byte[] buf, int len, out int ret);
}
'@
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$dir = Join-Path $Out "hv-probe-$stamp"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
$log = Join-Path $dir 'hv.txt'
function Log($s) { Write-Host $s; Add-Content -Path $log -Value $s -Encoding ASCII }
function Bits([uint32]$v, [string[]]$names) { $r=@(); for ($i=0; $i -lt $names.Count; $i++) { if ($v -band ([uint32]1 -shl $i)) { $r += $names[$i] } }; $r -join ', ' }

$b = New-Object byte[] 112; $ret = 0
$st = [ZsHv]::NtQuerySystemInformation(0x9F, $b, 112, [ref]$ret)
Log ("SystemHypervisorDetailInformation status=0x{0:X8} ret={1}" -f $st, $ret)
$names = 'VendorAndMax(0x40000000)','Interface(0x40000001)','Version(0x40000002)','Features(0x40000003)','HwFeatures(0x40000006)','Enlightenment(0x40000004)','Limits(0x40000005)'
for ($k=0; $k -lt 7; $k++) {
  $d = 0..3 | ForEach-Object { [BitConverter]::ToUInt32($b, $k*16 + $_*4) }
  Log ("{0}: EAX=0x{1:X8} EBX=0x{2:X8} ECX=0x{3:X8} EDX=0x{4:X8}" -f $names[$k], $d[0], $d[1], $d[2], $d[3])
  if ($k -eq 0) { $v = [Text.Encoding]::ASCII.GetString($b, 4, 12); Log "  vendor: $v" }
  if ($k -eq 4) { Log ("  hw features used: " + (Bits $d[0] @('ApicOverlayAssist','MsrBitmaps','ArchPerfCounters','SLAT','DmaRemapping','InterruptRemapping','MemoryPatrolScrubber','DmaProtection','HpetRequested','SyntheticTimersVolatile'))) }
  if ($k -eq 5) { Log ("  recommendations: " + (Bits $d[0] @('HypercallAddressSpaceSwitch','HypercallLocalTlbFlush','HypercallRemoteTlbFlush','MsrApicAccess','MsrSystemReset','RelaxedTiming','DmaRemapping','InterruptRemapping','X2ApicMsrs','DeprecateAutoEoi','SyntheticClusterIpi','ExProcessorMasks','Nested','IntForMbec','EnlightenedVmcs'))) }
  if ($k -eq 3) { Log ("  partition privileges (EBX): " + (Bits $d[1] @('CreatePartitions','AccessPartitionId','AccessMemoryPool','AdjustMessageBuffers','PostMessages','SignalEvents','CreatePort','ConnectPort','AccessStats','Rsvd9','Rsvd10','Debugging','CpuManagement','ConfigureProfiler','EnableExpandedStackwalking','Rsvd15','AccessVsm','AccessVpRegisters','Rsvd18','Rsvd19','EnableExtendedHypercalls','StartVirtualProcessor'))) }
}

$dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction SilentlyContinue
if ($dg) {
  Log ("DeviceGuard: VBS status={0} (0 off,1 configured,2 running); services running={1}; configured={2}; props={3}" -f $dg.VirtualizationBasedSecurityStatus, ($dg.SecurityServicesRunning -join ','), ($dg.SecurityServicesConfigured -join ','), ($dg.AvailableSecurityProperties -join ','))
}
$cs = Get-CimInstance Win32_ComputerSystem
Log ("HypervisorPresent={0}" -f $cs.HypervisorPresent)

$prov = (logman query providers) -split "`r?`n" | Where-Object { $_ -match 'Hyper-V|Interrupt|Hypervisor|Hal' }
Log "ETW providers (Hyper-V / Interrupt / Hal):"; $prov | ForEach-Object { Log "  $_" }
foreach ($line in $prov) {
  $name = ($line -replace '\s+\{.*$','').Trim()
  if (-not $name) { continue }
  $ev = wevtutil gp "$name" /ge /gm:false 2>$null
  if (-not $ev) { continue }
  $txt = $ev -join "`n"
  $hits = [regex]::Matches($txt, '(?m)^\s*(value|symbol|message):.*(Interrupt|Retarget|Steer|Msi|Remap).*$') | ForEach-Object { $_.Value.Trim() }
  if ($hits) { Log "== $name"; $hits | Select-Object -First 40 | ForEach-Object { Log "   $_" } }
}
Log "Output: $dir"
