using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.SystemInformation;
using ZSets.Core.Topology;

namespace ZSets.Win32;

/// <summary>
/// Reads the CPU topology of the running machine. Read-only: it opens no process handle and
/// needs no privilege, so it is safe to run next to any game or anti-cheat.
/// </summary>
public static class TopologyReader
{
    private const int ErrorInsufficientBuffer = 122;

    /// <summary>Captures a snapshot of the current machine.</summary>
    /// <param name="timeProvider">Clock used for <see cref="TopologySnapshot.CapturedAtUtc"/>.</param>
    /// <returns>The raw snapshot.</returns>
    /// <exception cref="Win32Exception">A Windows API call failed.</exception>
    public static TopologySnapshot Capture(TimeProvider? timeProvider = null) =>
        new(
            TopologySnapshot.CurrentSchemaVersion,
            "GetSystemCpuSetInformation + GetLogicalProcessorInformationEx",
            ReadProcessorName(),
            (timeProvider ?? TimeProvider.System).GetUtcNow(),
            ReadCpuSets(),
            ReadCaches());

    /// <summary>Reads every CPU Set of the system.</summary>
    /// <returns>One entry per logical processor.</returns>
    public static unsafe IReadOnlyList<CpuSetEntry> ReadCpuSets()
    {
        uint length = 0;
        // The size query fails with ERROR_INSUFFICIENT_BUFFER and fills in the length. The Win32 metadata
        // does not mark this API as SetLastError, so the length itself is the success signal.
        _ = PInvoke.GetSystemCpuSetInformation(null, 0, &length, HANDLE.Null, 0);
        if (length == 0)
        {
            throw new Win32Exception("GetSystemCpuSetInformation returned no data.");
        }

        var buffer = new byte[length];
        var result = new List<CpuSetEntry>();
        fixed (byte* start = buffer)
        {
            if (!PInvoke.GetSystemCpuSetInformation((SYSTEM_CPU_SET_INFORMATION*)start, length, &length, HANDLE.Null, 0))
            {
                throw new Win32Exception("GetSystemCpuSetInformation failed.");
            }

            for (uint offset = 0; offset < length;)
            {
                var info = (SYSTEM_CPU_SET_INFORMATION*)(start + offset);
                if (info->Size == 0)
                {
                    break;
                }

                if (info->Type == CPU_SET_INFORMATION_TYPE.CpuSetInformation)
                {
                    ref var s = ref info->CpuSet;
                    result.Add(new CpuSetEntry(
                        s.Id,
                        s.Group,
                        s.LogicalProcessorIndex,
                        s.CoreIndex,
                        s.LastLevelCacheIndex,
                        s.NumaNodeIndex,
                        s.EfficiencyClass,
                        (CpuSetState)s.AllFlags,
                        s.SchedulingClass));
                }

                offset += info->Size;
            }
        }

        return result;
    }

    /// <summary>Reads every cache relationship (L1, L2, L3) and the logical processors sharing each cache.</summary>
    /// <returns>The caches.</returns>
    public static unsafe IReadOnlyList<CacheEntry> ReadCaches()
    {
        uint length = 0;
        if (!PInvoke.GetLogicalProcessorInformationEx(LOGICAL_PROCESSOR_RELATIONSHIP.RelationCache, null, &length))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != ErrorInsufficientBuffer || length == 0)
            {
                throw new Win32Exception(error, "GetLogicalProcessorInformationEx (size query) failed.");
            }
        }

        var buffer = new byte[length];
        var result = new List<CacheEntry>();
        fixed (byte* start = buffer)
        {
            if (!PInvoke.GetLogicalProcessorInformationEx(
                    LOGICAL_PROCESSOR_RELATIONSHIP.RelationCache, (SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX*)start, &length))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "GetLogicalProcessorInformationEx failed.");
            }

            for (uint offset = 0; offset < length;)
            {
                var info = (SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX*)(start + offset);
                if (info->Size == 0)
                {
                    break;
                }

                if (info->Relationship == LOGICAL_PROCESSOR_RELATIONSHIP.RelationCache)
                {
                    ref var cache = ref info->Cache;

                    // GroupCount is 0 on Windows builds older than 20H2; one mask is present then.
                    var groupCount = Math.Max((int)cache.GroupCount, 1);
                    var masks = (GROUP_AFFINITY*)Unsafe.AsPointer(ref cache.GroupMask);
                    var processors = new List<LogicalProcessorRef>();
                    for (var g = 0; g < groupCount; g++)
                    {
                        var mask = (ulong)masks[g].Mask;
                        for (var bit = 0; bit < 64; bit++)
                        {
                            if ((mask & (1UL << bit)) != 0)
                            {
                                processors.Add(new LogicalProcessorRef(masks[g].Group, (byte)bit));
                            }
                        }
                    }

                    result.Add(new CacheEntry(
                        cache.Level,
                        (CacheKind)(int)cache.Type,
                        cache.CacheSize,
                        cache.LineSize,
                        cache.Associativity,
                        processors));
                }

                offset += info->Size;
            }
        }

        return result;
    }

    private static string ReadProcessorName()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Unknown CPU";
    }
}
