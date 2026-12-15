<#
  zSets lab: list the APIC IDs from the ACPI MADT and the x2APIC cluster each one falls in (2026-12-15).
  Read-only, no elevation needed. Used to check whether the interrupt target blocks seen with
  InterruptSteeringFlags=0x1 (0-3, 4-7, 8-11, 12-15, 16-23, 24-27) are x2APIC logical clusters (APIC ID >> 4).
  Usage: powershell -NoProfile -ExecutionPolicy Bypass -File C:\zsets-lab\tools\apic-topology.ps1
#>
param([string]$Out = 'C:\zsets-lab\outputs')
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ZsFw {
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetSystemFirmwareTable(uint provider, uint id, byte[] buf, uint size);
    public static byte[] Get(string provider, string id) {
        uint p = (uint)(provider[0] << 24 | provider[1] << 16 | provider[2] << 8 | provider[3]);
        uint t = (uint)(id[3] << 24 | id[2] << 16 | id[1] << 8 | id[0]);
        uint n = GetSystemFirmwareTable(p, t, null, 0);
        byte[] b = new byte[n];
        GetSystemFirmwareTable(p, t, b, n);
        return b;
    }
}
'@
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$dir = Join-Path $Out "apic-topology-$stamp"; New-Item -ItemType Directory -Force -Path $dir | Out-Null
$madt = [ZsFw]::Get('ACPI', 'APIC')
$len = [BitConverter]::ToUInt32($madt, 4)
$rows = @(); $order = 0; $off = 44
while ($off -lt $len) {
    $type = $madt[$off]; $elen = $madt[$off + 1]
    if ($elen -eq 0) { break }
    if ($type -eq 0) {
        $flags = [BitConverter]::ToUInt32($madt, $off + 4)
        $rows += [pscustomobject]@{ Order = $order; Kind = 'LAPIC'; ApicId = [int]$madt[$off + 3]; Enabled = [bool]($flags -band 1) }
        $order++
    } elseif ($type -eq 9) {
        $id = [BitConverter]::ToUInt32($madt, $off + 4); $flags = [BitConverter]::ToUInt32($madt, $off + 8)
        $rows += [pscustomobject]@{ Order = $order; Kind = 'X2APIC'; ApicId = [int]$id; Enabled = [bool]($flags -band 1) }
        $order++
    }
    $off += $elen
}
$rows = $rows | Where-Object Enabled
$i = 0
$rows = foreach ($r in $rows) {
    [pscustomobject]@{ MadtOrder = $r.Order; Kind = $r.Kind; ApicId = $r.ApicId; ApicIdHex = ('0x{0:X}' -f $r.ApicId);
        X2ApicCluster = ($r.ApicId -shr 4); X2ApicLogicalBit = ($r.ApicId -band 0xF); EnabledIndex = $i }
    $i++
}
$rows | Export-Csv -NoTypeInformation -Encoding ASCII -Path (Join-Path $dir 'apic.csv')
$rows | Format-Table -AutoSize | Out-String -Width 200 | Out-File -Encoding ASCII -FilePath (Join-Path $dir 'apic.txt')
$rows | Group-Object X2ApicCluster | ForEach-Object { "cluster {0}: MADT enabled index {1}" -f $_.Name, (($_.Group | ForEach-Object EnabledIndex) -join ',') } |
    Out-File -Append -Encoding ASCII -FilePath (Join-Path $dir 'apic.txt')
Get-Content (Join-Path $dir 'apic.txt')
Write-Host "Output: $dir"
