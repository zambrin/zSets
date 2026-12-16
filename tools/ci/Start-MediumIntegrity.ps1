# Starts a program at medium integrity from an elevated shell, as a double-click in Explorer would start it.
# CI uses it because the runner is elevated and the Windows App SDK does nothing about notifications there.
# Same pattern as Microsoft's "Designing Applications to Run at Low Integrity" sample, with the medium label.
param([Parameter(Mandatory)] [string] $CommandLine)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class MediumIntegrity
{
    [StructLayout(LayoutKind.Sequential)] struct SidAndAttributes { public IntPtr Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonation, int type, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSidToSid(string sid, out IntPtr psid);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int infoClass, ref SidAndAttributes info, int length);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr token, string app, string commandLine, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref StartupInfo si, out ProcessInformation pi);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    public static int Start(string commandLine)
    {
        IntPtr token, medium, sid;
        if (!OpenProcessToken(GetCurrentProcess(), 0x000B /* duplicate, query, assign primary */, out token)) throw new System.ComponentModel.Win32Exception();
        if (!DuplicateTokenEx(token, 0x02000000 /* maximum allowed */, IntPtr.Zero, 2 /* impersonation */, 1 /* primary */, out medium)) throw new System.ComponentModel.Win32Exception();
        if (!ConvertStringSidToSid("S-1-16-8192", out sid)) throw new System.ComponentModel.Win32Exception();
        var label = new SidAndAttributes { Sid = sid, Attributes = 0x20 /* SE_GROUP_INTEGRITY */ };
        if (!SetTokenInformation(medium, 25 /* TokenIntegrityLevel */, ref label, Marshal.SizeOf(label) + 12)) throw new System.ComponentModel.Win32Exception();
        var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)) };
        ProcessInformation pi;
        if (!CreateProcessAsUser(medium, null, commandLine, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi)) throw new System.ComponentModel.Win32Exception();
        return pi.dwProcessId;
    }
}
'@
[MediumIntegrity]::Start($CommandLine)
