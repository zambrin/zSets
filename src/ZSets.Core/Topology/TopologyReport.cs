using System.Globalization;
using System.Text;

namespace ZSets.Core.Topology;

/// <summary>Human-readable report of a <see cref="CpuTopology"/>, printed by <c>zsets topology</c>.</summary>
public static class TopologyReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Formats the full report: summary, Coreinfo-style map, cores table and clusters.</summary>
    /// <param name="topology">The topology.</param>
    /// <returns>Multi-line text that ends with a newline.</returns>
    public static string Format(CpuTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        var sb = new StringBuilder();

        sb.AppendLine(Inv, $"CPU: {topology.ProcessorName}");
        sb.AppendLine(Inv,
            $"Logical processors: {topology.LogicalProcessors.Count} | Physical cores: {topology.Cores.Count} | Groups: {topology.Groups.Count} | Last-level cache domains: {topology.LastLevelCacheDomains.Count}");
        sb.AppendLine(Inv, $"Hybrid: {(topology.IsHybrid ? "yes" : "no")} | {Summary(topology)}");
        var preferred = PreferredCores(topology);
        if (preferred.Count > 0)
        {
            sb.AppendLine(Inv, $"Preferred cores (highest scheduling class): {string.Join(", ", preferred.Select(Label))}");
        }
        sb.AppendLine();

        sb.AppendLine("Logical to physical map (compare with Coreinfo):");
        foreach (var line in CoreMap(topology))
        {
            sb.AppendLine(line);
        }

        sb.AppendLine();
        sb.AppendLine("Core  Kind          Class  Sched  LLC  NUMA  L2 cluster  Logical processors (CPU Set ID)  State");
        foreach (var core in topology.Cores)
        {
            var lps = string.Join(", ", core.LogicalProcessors.Select(lp => $"{lp.Ref} (0x{lp.CpuSetId:X})"));
            var state = State(core);
            var cluster = core.ClusterNumber < 0 ? "?" : $"L2#{core.ClusterNumber}";
            sb.AppendLine(Inv,
                $"{Label(core),-5} {core.Kind,-13} {core.EfficiencyClass,5}  {core.Primary.SchedulingClass,5}  {core.LastLevelCacheIndex,3}  {core.NumaNodeIndex,4}  {cluster,-10}  {lps,-31}  {(state.Length == 0 ? "-" : state)}");
        }

        var shared = topology.Clusters.Where(c => c.CoreNumbers.Count > 1).ToList();
        if (shared.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Shared L2 clusters:");
            foreach (var cluster in shared)
            {
                var cores = cluster.CoreNumbers.Select(n => topology.Cores[n]).ToList();
                var lps = cores.SelectMany(c => c.LogicalProcessors).Select(lp => lp.Ref.ToString());
                sb.AppendLine(Inv,
                    $"L2#{cluster.Number}: {cluster.L2SizeBytes / (1024 * 1024)} MB, {cores[0].Kind} cores {string.Join(", ", cores.Select(Label))} (logical {string.Join(", ", lps)})");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// One line per physical core in the format Coreinfo uses for its "Logical to Physical Processor Map":
    /// one character per logical processor, <c>*</c> for the core's threads and <c>-</c> elsewhere.
    /// </summary>
    /// <param name="topology">The topology.</param>
    /// <returns>The map lines.</returns>
    public static IReadOnlyList<string> CoreMap(CpuTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        var all = topology.LogicalProcessors.Select(lp => lp.Ref).ToList();
        var lines = new List<string>(topology.Cores.Count);
        foreach (var core in topology.Cores)
        {
            var mine = core.LogicalProcessors.Select(lp => lp.Ref).ToHashSet();
            var bits = new string([.. all.Select(r => mine.Contains(r) ? '*' : '-')]);
            var kind = core.Kind switch
            {
                CoreKind.Performance => " [P-CORE]",
                CoreKind.Efficiency => " [E-CORE]",
                CoreKind.Intermediate => " [MID-CORE]",
                _ => string.Empty,
            };
            var smt = core.HasSmt ? " (Hyperthreaded)" : string.Empty;
            lines.Add(string.Create(Inv, $"{bits}  Physical Processor {core.Number,-4}{kind}{smt}").TrimEnd());
        }

        return lines;
    }

    /// <summary>
    /// Cores whose scheduling class is the highest on the machine, when classes differ. On Intel parts these are the
    /// "favored" cores that reach the highest turbo clocks.
    /// </summary>
    /// <param name="topology">The topology.</param>
    /// <returns>The preferred cores, or an empty list when every core has the same class.</returns>
    public static IReadOnlyList<PhysicalCore> PreferredCores(CpuTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        var classes = topology.Cores.Select(c => c.Primary.SchedulingClass).Distinct().ToList();
        if (classes.Count < 2)
        {
            return [];
        }

        var max = classes.Max();
        return [.. topology.Cores.Where(c => c.Primary.SchedulingClass == max)];
    }

    private static string State(PhysicalCore core)
    {
        var flags = core.LogicalProcessors.Select(lp => lp.Flags).Distinct().ToList();
        if (flags.Count == 1)
        {
            return flags[0] == CpuSetState.None ? string.Empty : flags[0].ToString();
        }

        // Threads of one core differ (for example one SMT sibling parked): show each thread.
        return string.Join(" ", core.LogicalProcessors
            .Where(lp => lp.Flags != CpuSetState.None)
            .Select(lp => string.Create(Inv, $"{lp.Ref}:{lp.Flags}")));
    }

    /// <summary>Short label of a core: <c>P3</c>, <c>E12</c>, <c>M5</c> (intermediate) or <c>C0</c> (uniform).</summary>
    /// <param name="core">The core.</param>
    /// <returns>The label.</returns>
    public static string Label(PhysicalCore core) => core.Kind switch
    {
        CoreKind.Performance => $"P{core.Number}",
        CoreKind.Efficiency => $"E{core.Number}",
        CoreKind.Intermediate => $"M{core.Number}",
        _ => $"C{core.Number}",
    };

    private static string Summary(CpuTopology topology) =>
        string.Join(", ", topology.Cores
            .GroupBy(c => c.Kind)
            .Select(g =>
            {
                var smt = g.Count(c => c.HasSmt);
                var suffix = smt == g.Count() ? " with SMT" : smt == 0 ? string.Empty : $" ({smt} with SMT)";
                return string.Create(Inv, $"{g.Count()} {g.Key}{suffix}");
            }));
}
