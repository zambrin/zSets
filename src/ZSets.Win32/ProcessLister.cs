using System.Diagnostics;
using System.Runtime.InteropServices;
using ZSets.Core.Policies;

namespace ZSets.Win32;

/// <summary>
/// Lists running processes for the policy engine. Reads the system process list only (the same data Task Manager's
/// list comes from): it opens no process handle (ADR-0005, rule 6).
/// </summary>
public static partial class ProcessLister
{
    private const int SystemProcessInformation = 5;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    // SYSTEM_PROCESS_INFORMATION on 64-bit Windows (x64 and ARM64). Documented in winternl.h; the offsets of the fields
    // read here have been stable since Windows Vista.
    private const int OffsetNextEntry = 0;
    private const int OffsetCreateTime = 32;
    private const int OffsetImageNameLength = 56;
    private const int OffsetImageNameBuffer = 64;
    private const int OffsetProcessId = 80;
    private const int OffsetParentProcessId = 88;
    private const int OffsetSessionId = 100;

    /// <summary>Takes a snapshot of running processes.</summary>
    /// <returns>ID, image name, session, parent ID and creation time of each process.</returns>
    public static IReadOnlyList<ProcessInfo> Snapshot() =>
        Environment.Is64BitProcess ? SnapshotNative() : SnapshotManaged();

    /// <summary>The Windows session of the calling process.</summary>
    /// <returns>Session ID.</returns>
    public static int CurrentSessionId()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    private static unsafe List<ProcessInfo> SnapshotNative()
    {
        var size = 512 * 1024;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var buffer = NativeMemory.Alloc((nuint)size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buffer, (uint)size, out var needed);
                if (status == StatusInfoLengthMismatch)
                {
                    // The list grows between calls: ask for more than reported.
                    size = Math.Max(size * 2, (int)needed + (64 * 1024));
                    continue;
                }

                if (status < 0)
                {
                    throw new InvalidOperationException($"NtQuerySystemInformation failed with NTSTATUS 0x{status:X8}.");
                }

                return Parse((byte*)buffer);
            }
            finally
            {
                NativeMemory.Free(buffer);
            }
        }

        throw new InvalidOperationException("NtQuerySystemInformation kept asking for a larger buffer.");
    }

    private static unsafe List<ProcessInfo> Parse(byte* first)
    {
        var result = new List<ProcessInfo>();
        var entry = first;
        while (true)
        {
            var id = (int)*(nint*)(entry + OffsetProcessId);
            var parent = (int)*(nint*)(entry + OffsetParentProcessId);
            var created = *(long*)(entry + OffsetCreateTime);
            var session = (int)*(uint*)(entry + OffsetSessionId);
            var nameBytes = *(ushort*)(entry + OffsetImageNameLength);
            var namePtr = *(char**)(entry + OffsetImageNameBuffer);
            var name = nameBytes == 0 || namePtr is null
                ? (id == 0 ? "Idle" : string.Empty)
                : new string(namePtr, 0, nameBytes / 2);

            // Same convention as Process.ProcessName: no ".exe". The engine accepts names with or without it.
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^4];
            }

            result.Add(new ProcessInfo(id, name, session, parent, created));

            var next = *(uint*)(entry + OffsetNextEntry);
            if (next == 0)
            {
                return result;
            }

            entry += next;
        }
    }

    private static List<ProcessInfo> SnapshotManaged()
    {
        // 32-bit fallback: no parent IDs, so game chains reduce to the game's executables.
        var result = new List<ProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                result.Add(new ProcessInfo(process.Id, process.ProcessName, process.SessionId));
            }
        }

        return result;
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQuerySystemInformation(int systemInformationClass, void* systemInformation, uint length, out uint returnLength);
}
