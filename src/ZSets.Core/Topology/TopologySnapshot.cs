namespace ZSets.Core.Topology;

/// <summary>
/// Raw, serializable capture of what Windows reports about the CPU. It is the input of
/// <see cref="TopologyBuilder"/> and the format of the JSON fixtures used by the tests.
/// </summary>
/// <param name="SchemaVersion">Format version of this document. Bump on breaking changes.</param>
/// <param name="Source">Where the data came from, for example <c>GetSystemCpuSetInformation</c> or <c>synthesized</c>.</param>
/// <param name="ProcessorName">Marketing name of the CPU, as reported by the registry.</param>
/// <param name="CapturedAtUtc">When the snapshot was taken.</param>
/// <param name="CpuSets">One entry per CPU Set (one per logical processor).</param>
/// <param name="Caches">Cache relationships (L2 and L3 at least) as reported by <c>GetLogicalProcessorInformationEx</c>.</param>
public sealed record TopologySnapshot(
    int SchemaVersion,
    string Source,
    string ProcessorName,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<CpuSetEntry> CpuSets,
    IReadOnlyList<CacheEntry> Caches)
{
    /// <summary>The schema version this build writes and understands.</summary>
    public const int CurrentSchemaVersion = 1;
}

/// <summary>
/// One <c>SYSTEM_CPU_SET_INFORMATION</c> record.
/// </summary>
/// <param name="Id">CPU Set ID used by <c>SetProcessDefaultCpuSets</c>. Not the same as the logical processor index.</param>
/// <param name="Group">Processor group.</param>
/// <param name="LogicalProcessorIndex">Group-relative logical processor index.</param>
/// <param name="CoreIndex">Group-relative identifier of the physical core. Logical processors with the same value are SMT siblings.</param>
/// <param name="LastLevelCacheIndex">Group-relative identifier of the last-level cache (one per CCD on multi-CCD AMD parts).</param>
/// <param name="NumaNodeIndex">NUMA node.</param>
/// <param name="EfficiencyClass">Higher means faster and less efficient. On Intel hybrid parts P-cores report a higher value than E-cores.</param>
/// <param name="Flags">Raw <c>AllFlags</c> byte. See <see cref="CpuSetState"/>.</param>
/// <param name="SchedulingClass">Scheduling class reported by Windows (preferred core hint).</param>
public sealed record CpuSetEntry(
    uint Id,
    ushort Group,
    byte LogicalProcessorIndex,
    byte CoreIndex,
    byte LastLevelCacheIndex,
    byte NumaNodeIndex,
    byte EfficiencyClass,
    CpuSetState Flags,
    byte SchedulingClass);

/// <summary>Bits of <c>SYSTEM_CPU_SET_INFORMATION.AllFlags</c>.</summary>
[Flags]
public enum CpuSetState : byte
{
    /// <summary>No flag set.</summary>
    None = 0,
    /// <summary>The core is parked by the power manager.</summary>
    Parked = 0x1,
    /// <summary>Reserved for exclusive use by some process.</summary>
    Allocated = 0x2,
    /// <summary>Reserved for the process that made the query.</summary>
    AllocatedToTargetProcess = 0x4,
    /// <summary>Reserved for real-time use.</summary>
    RealTime = 0x8,
}

/// <summary>Kind of cache, as in <c>PROCESSOR_CACHE_TYPE</c>.</summary>
public enum CacheKind
{
    /// <summary>Unified data and instruction cache.</summary>
    Unified = 0,
    /// <summary>Instruction cache.</summary>
    Instruction = 1,
    /// <summary>Data cache.</summary>
    Data = 2,
    /// <summary>Trace cache.</summary>
    Trace = 3,
}

/// <summary>One <c>CACHE_RELATIONSHIP</c>: a cache and the logical processors that share it.</summary>
/// <param name="Level">1, 2 or 3.</param>
/// <param name="Kind">Unified, data or instruction.</param>
/// <param name="SizeBytes">Size in bytes.</param>
/// <param name="LineSize">Cache line size in bytes.</param>
/// <param name="Associativity">Ways of associativity (255 means fully associative).</param>
/// <param name="Processors">Logical processors that share this cache.</param>
public sealed record CacheEntry(
    byte Level,
    CacheKind Kind,
    long SizeBytes,
    int LineSize,
    int Associativity,
    IReadOnlyList<LogicalProcessorRef> Processors);

/// <summary>Identifies a logical processor across processor groups.</summary>
/// <param name="Group">Processor group.</param>
/// <param name="Index">Group-relative logical processor index.</param>
public readonly record struct LogicalProcessorRef(ushort Group, byte Index) : IComparable<LogicalProcessorRef>
{
    /// <inheritdoc />
    public int CompareTo(LogicalProcessorRef other) =>
        Group != other.Group ? Group.CompareTo(other.Group) : Index.CompareTo(other.Index);

    /// <summary>Compares two references by group, then index.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when <paramref name="left"/> sorts first.</returns>
    public static bool operator <(LogicalProcessorRef left, LogicalProcessorRef right) => left.CompareTo(right) < 0;

    /// <summary>Compares two references by group, then index.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when <paramref name="left"/> sorts last.</returns>
    public static bool operator >(LogicalProcessorRef left, LogicalProcessorRef right) => left.CompareTo(right) > 0;

    /// <summary>Compares two references by group, then index.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when <paramref name="left"/> does not sort last.</returns>
    public static bool operator <=(LogicalProcessorRef left, LogicalProcessorRef right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two references by group, then index.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when <paramref name="left"/> does not sort first.</returns>
    public static bool operator >=(LogicalProcessorRef left, LogicalProcessorRef right) => left.CompareTo(right) >= 0;

    /// <inheritdoc />
    public override string ToString() => Group == 0 ? Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{Group}:{Index}";
}
