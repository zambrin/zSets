# h3-inherit.ps1 - Issue #8 / H3: are process default CPU Sets inherited by child processes?
# Non-persistent: only this PowerShell process and the children it starts are touched; all exit at the end.
# Runs non-elevated. CPU Set ID = 0x100 + logical processor index (i7-14700K: LP16/17 = E-cores).

$ErrorActionPreference = 'Stop'
$stamp   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd_HHmm') + 'Z'
$outDir  = 'C:\zsets-lab\bench'
$outFile = Join-Path $outDir "h3-inherit-$stamp.txt"
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$lines = New-Object System.Collections.Generic.List[string]
function Out-Log([string]$s) { Write-Host $s; $lines.Add($s) }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CpuSetsH3 {
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool SetProcessDefaultCpuSets(IntPtr hProcess, uint[] ids, uint count);
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool GetProcessDefaultCpuSets(IntPtr hProcess, uint[] ids, uint count, out uint requiredCount);
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")]
    public static extern IntPtr GetCurrentProcess();
}
'@

$PROCESS_QUERY_LIMITED_INFORMATION = 0x1000

function Get-Sets([int]$procId) {
    $h = [CpuSetsH3]::OpenProcess($PROCESS_QUERY_LIMITED_INFORMATION, $false, $procId)
    if ($h -eq [IntPtr]::Zero) { return "<OpenProcess failed, err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())>" }
    try {
        $buf = New-Object uint32[] 64
        [uint32]$req = 0
        $ok = [CpuSetsH3]::GetProcessDefaultCpuSets($h, $buf, 64, [ref]$req)
        if (-not $ok) {
            $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
            if ($err -eq 122) { # ERROR_INSUFFICIENT_BUFFER
                $buf = New-Object uint32[] $req
                $ok = [CpuSetsH3]::GetProcessDefaultCpuSets($h, $buf, $req, [ref]$req)
                if (-not $ok) { return "<GetProcessDefaultCpuSets failed, err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())>" }
            } else { return "<GetProcessDefaultCpuSets failed, err=$err>" }
        }
        if ($req -eq 0) { return '(empty - no default CPU Set)' }
        return (($buf[0..($req-1)] | ForEach-Object { '0x{0:X}' -f $_ }) -join ', ')
    } finally { [void][CpuSetsH3]::CloseHandle($h) }
}

function Get-Aff([int]$procId) {
    try { '0x{0:X}' -f [int64](Get-Process -Id $procId).ProcessorAffinity } catch { "<n/a: $($_.Exception.Message)>" }
}

function Get-Descendants([int]$procId) {
    $all = Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,Name
    $result = @(); $queue = @($procId)
    while ($queue.Count -gt 0) {
        $p = $queue[0]; $queue = @($queue | Select-Object -Skip 1)
        foreach ($c in ($all | Where-Object { $_.ParentProcessId -eq $p })) { $result += $c; $queue += [int]$c.ProcessId }
    }
    $result
}

$scriptStart = Get-Date
$notepadBefore = @(Get-Process notepad -ErrorAction SilentlyContinue | ForEach-Object Id)

Out-Log "=== H3 CPU Sets inheritance test - $stamp ==="
$cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
Out-Log ("OS: {0} | [Environment]::OSVersion = {1} | CurrentBuild.UBR = {2}.{3} | DisplayVersion = {4}" -f $cv.ProductName, [Environment]::OSVersion.VersionString, $cv.CurrentBuild, $cv.UBR, $cv.DisplayVersion)
Out-Log ("PowerShell: {0} | Elevated: {1} | Self PID: {2}" -f $PSVersionTable.PSVersion, ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator), $PID)
Out-Log ''

# Step A
Out-Log "[A] Self default CPU Sets (before): $(Get-Sets $PID)"
Out-Log "[A] Self ProcessorAffinity: $(Get-Aff $PID)"

# Step B
$ids = [uint32[]]@(0x110, 0x111)
$ok = [CpuSetsH3]::SetProcessDefaultCpuSets([CpuSetsH3]::GetCurrentProcess(), $ids, [uint32]$ids.Length)
$err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
Out-Log "[B] SetProcessDefaultCpuSets(self, 0x110,0x111) -> $ok$(if (-not $ok) { " (err=$err)" })"
Out-Log "[B] Self default CPU Sets (after):  $(Get-Sets $PID)"
Out-Log "[B] Self ProcessorAffinity: $(Get-Aff $PID)"
Out-Log ''

# Step C
$gcFile = Join-Path $env:TEMP 'h3-gc.txt'
if (Test-Path $gcFile) { Remove-Item $gcFile -Force }
$childCmd = "Start-Process -PassThru ping -ArgumentList '-n','20','127.0.0.1' -WindowStyle Hidden | ForEach-Object Id | Out-File -Encoding ascii `"$gcFile`"; Start-Sleep 20"
$enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($childCmd))

$children = [ordered]@{}
$children['powershell (Start-Sleep 20, spawns ping grandchild)'] = Start-Process powershell -ArgumentList '-NoProfile','-EncodedCommand',$enc -PassThru -WindowStyle Hidden
$children['cmd /c ping -n 20 127.0.0.1'] = Start-Process cmd -ArgumentList '/c','ping','-n','20','127.0.0.1' -PassThru -WindowStyle Hidden
$children['notepad.exe'] = Start-Process notepad.exe -PassThru
Start-Sleep -Seconds 2

foreach ($k in $children.Keys) {
    $c = $children[$k]
    $alive = -not $c.HasExited
    Out-Log "[C] Child: $k | PID $($c.Id) | alive=$alive"
    Out-Log "      default CPU Sets: $(if ($alive) { Get-Sets $c.Id } else { '<exited>' })"
    Out-Log "[D]   ProcessorAffinity: $(if ($alive) { Get-Aff $c.Id } else { '<exited>' })"
    foreach ($d in (Get-Descendants $c.Id)) {
        Out-Log "      descendant: $($d.Name) PID $($d.ProcessId) (parent $($d.ParentProcessId)) | sets: $(Get-Sets $d.ProcessId) | affinity: $(Get-Aff $d.ProcessId)"
    }
}

# grandchild from powershell child (via file)
for ($i = 0; $i -lt 10 -and -not (Test-Path $gcFile); $i++) { Start-Sleep -Milliseconds 300 }
if (Test-Path $gcFile) {
    $gc = [int]((Get-Content $gcFile -Raw).Trim())
    Out-Log "[C] Grandchild (ping started by powershell child) PID $gc | sets: $(Get-Sets $gc)"
    Out-Log "[D]   Grandchild ProcessorAffinity: $(Get-Aff $gc)"
} else { Out-Log '[C] Grandchild PID file not found' }

# Notepad on Win11 may be redirected to the packaged app: show any new notepad process too
$newNotepads = @(Get-Process notepad -ErrorAction SilentlyContinue | Where-Object { $notepadBefore -notcontains $_.Id -and $_.StartTime -ge $scriptStart })
foreach ($n in $newNotepads) {
    if ($n.Id -ne $children['notepad.exe'].Id) {
        Out-Log "[C] Extra new notepad process PID $($n.Id) (packaged-app redirect?) | sets: $(Get-Sets $n.Id) | affinity: $(Get-Aff $n.Id)"
    }
}
Out-Log ''

# Step E
$ok = [CpuSetsH3]::SetProcessDefaultCpuSets([CpuSetsH3]::GetCurrentProcess(), $null, 0)
Out-Log "[E] Clear self default CPU Sets -> $ok | now: $(Get-Sets $PID)"
$toStop = @()
foreach ($c in $children.Values) { $toStop += [int]$c.Id; $toStop += @(Get-Descendants $c.Id | ForEach-Object { [int]$_.ProcessId }) }
if ($gc) { $toStop += $gc }
$toStop += @($newNotepads | ForEach-Object Id)
foreach ($p in ($toStop | Select-Object -Unique)) { try { Stop-Process -Id $p -Force -ErrorAction Stop } catch {} }
if (Test-Path $gcFile) { Remove-Item $gcFile -Force }
Out-Log "[E] Stopped PIDs: $(($toStop | Select-Object -Unique) -join ', ')"
Out-Log 'cleaned up'

$lines | Out-File -FilePath $outFile -Encoding utf8
Write-Host "Saved: $outFile"
