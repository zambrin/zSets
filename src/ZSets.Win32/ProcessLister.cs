using System.Diagnostics;
using ZSets.Core.Policies;

namespace ZSets.Win32;

/// <summary>
/// Lists running processes for the policy engine. Uses the system process list only (the same data Task Manager's
/// list comes from): it opens no process handle (ADR-0005, rule 6).
/// </summary>
public static class ProcessLister
{
    /// <summary>Takes a snapshot of running processes.</summary>
    /// <returns>ID, image name and session of each process.</returns>
    public static IReadOnlyList<ProcessInfo> Snapshot()
    {
        var result = new List<ProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                // ProcessName drops ".exe"; the engine accepts names with or without it.
                result.Add(new ProcessInfo(process.Id, process.ProcessName, process.SessionId));
            }
        }

        return result;
    }

    /// <summary>The Windows session of the calling process.</summary>
    /// <returns>Session ID.</returns>
    public static int CurrentSessionId()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }
}
