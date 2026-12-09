namespace ZSets.Core.Topology;

/// <summary>What a physical core is, derived from its efficiency class.</summary>
public enum CoreKind
{
    /// <summary>All cores report the same efficiency class (classic, non-hybrid CPU).</summary>
    Uniform,
    /// <summary>Highest efficiency class on a hybrid CPU (Intel P-core).</summary>
    Performance,
    /// <summary>Lowest efficiency class on a hybrid CPU (Intel E-core, or LP E-core on three-tier parts).</summary>
    Efficiency,
    /// <summary>A class between the highest and the lowest on CPUs with three or more tiers.</summary>
    Intermediate,
}

/// <summary>A logical processor (hardware thread) with its CPU Set data.</summary>
/// <param name="Ref">Group and index.</param>
/// <param name="CpuSetId">CPU Set ID to pass to <c>SetProcessDefaultCpuSets</c>.</param>
/// <param name="Flags">Parked / allocated flags at capture time.</param>
/// <param name="SchedulingClass">Scheduling class hint.</param>
public sealed record LogicalProcessor(LogicalProcessorRef Ref, uint CpuSetId, CpuSetState Flags, byte SchedulingClass);

/// <summary>A physical core and its logical processors (two when SMT/Hyper-Threading is on).</summary>
/// <param name="Number">Zero-based number, ordered by first logical processor, as Coreinfo numbers physical processors.</param>
/// <param name="Kind">Performance, efficiency, etc.</param>
/// <param name="EfficiencyClass">Raw efficiency class.</param>
/// <param name="LastLevelCacheIndex">Last-level cache domain (CCD on multi-CCD AMD).</param>
/// <param name="NumaNodeIndex">NUMA node.</param>
/// <param name="ClusterNumber">Index into <see cref="CpuTopology.Clusters"/> of the L2 cluster this core belongs to, or -1 if unknown.</param>
/// <param name="LogicalProcessors">Hardware threads of the core, first one is the primary thread.</param>
public sealed record PhysicalCore(
    int Number,
    CoreKind Kind,
    byte EfficiencyClass,
    byte LastLevelCacheIndex,
    byte NumaNodeIndex,
    int ClusterNumber,
    IReadOnlyList<LogicalProcessor> LogicalProcessors)
{
    /// <summary>True when the core exposes more than one hardware thread.</summary>
    public bool HasSmt => LogicalProcessors.Count > 1;

    /// <summary>The first hardware thread of the core.</summary>
    public LogicalProcessor Primary => LogicalProcessors[0];
}

/// <summary>A group of cores that share one L2 cache (an Intel E-core module, or a single P-core).</summary>
/// <param name="Number">Zero-based number, ordered by first logical processor.</param>
/// <param name="L2SizeBytes">Size of the shared L2.</param>
/// <param name="CoreNumbers">Physical cores in the cluster.</param>
public sealed record CoreCluster(int Number, long L2SizeBytes, IReadOnlyList<int> CoreNumbers);

/// <summary>
/// Normalized CPU topology: physical cores with their kind, SMT siblings, L2 clusters and last-level cache domains.
/// Built from a <see cref="TopologySnapshot"/> by <see cref="TopologyBuilder"/>.
/// </summary>
/// <param name="ProcessorName">Marketing name of the CPU.</param>
/// <param name="Cores">Physical cores ordered by first logical processor.</param>
/// <param name="Clusters">L2 clusters ordered by first logical processor.</param>
/// <param name="IsHybrid">True when cores report more than one efficiency class.</param>
public sealed record CpuTopology(
    string ProcessorName,
    IReadOnlyList<PhysicalCore> Cores,
    IReadOnlyList<CoreCluster> Clusters,
    bool IsHybrid)
{
    /// <summary>All logical processors ordered by group and index.</summary>
    public IReadOnlyList<LogicalProcessor> LogicalProcessors { get; } =
        [.. Cores.SelectMany(c => c.LogicalProcessors).OrderBy(lp => lp.Ref)];

    /// <summary>Distinct processor groups in use.</summary>
    public IReadOnlyList<ushort> Groups { get; } =
        [.. Cores.SelectMany(c => c.LogicalProcessors).Select(lp => lp.Ref.Group).Distinct().Order()];

    /// <summary>Distinct last-level cache domains (two on a dual-CCD Ryzen, one on Intel desktop parts).</summary>
    public IReadOnlyList<byte> LastLevelCacheDomains { get; } =
        [.. Cores.Select(c => c.LastLevelCacheIndex).Distinct().Order()];

    /// <summary>Cores of a given kind.</summary>
    /// <param name="kind">Kind to filter on.</param>
    /// <returns>The matching cores in order.</returns>
    public IEnumerable<PhysicalCore> CoresOf(CoreKind kind) => Cores.Where(c => c.Kind == kind);
}
