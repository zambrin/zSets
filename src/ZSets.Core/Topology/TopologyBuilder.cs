namespace ZSets.Core.Topology;

/// <summary>Turns a raw <see cref="TopologySnapshot"/> into a <see cref="CpuTopology"/>.</summary>
public static class TopologyBuilder
{
    /// <summary>Builds the normalized topology.</summary>
    /// <param name="snapshot">Raw data from Windows or from a fixture.</param>
    /// <returns>The topology.</returns>
    /// <exception cref="TopologyException">The snapshot is empty or inconsistent.</exception>
    public static CpuTopology Build(TopologySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Validate(snapshot);

        // Logical processors that share (Group, CoreIndex) are SMT siblings of one physical core.
        var coreGroups = snapshot.CpuSets
            .GroupBy(s => (s.Group, s.CoreIndex))
            .Select(g => g.OrderBy(s => s.LogicalProcessorIndex).ToList())
            .OrderBy(g => g[0].Group)
            .ThenBy(g => g[0].LogicalProcessorIndex)
            .ToList();

        foreach (var group in coreGroups)
        {
            if (group.Select(s => s.EfficiencyClass).Distinct().Count() > 1)
            {
                throw new TopologyException(
                    $"Core {group[0].CoreIndex} in group {group[0].Group} mixes efficiency classes.");
            }
        }

        var classes = coreGroups.Select(g => g[0].EfficiencyClass).Distinct().Order().ToList();
        var isHybrid = classes.Count > 1;
        var l2Clusters = BuildL2Clusters(snapshot.Caches);

        var cores = new List<PhysicalCore>(coreGroups.Count);
        for (var number = 0; number < coreGroups.Count; number++)
        {
            var sets = coreGroups[number];
            var first = sets[0];
            var primary = new LogicalProcessorRef(first.Group, first.LogicalProcessorIndex);
            var clusterNumber = l2Clusters.FindIndex(c => c.Processors.Contains(primary));
            cores.Add(new PhysicalCore(
                Number: number,
                Kind: KindOf(first.EfficiencyClass, classes),
                EfficiencyClass: first.EfficiencyClass,
                LastLevelCacheIndex: first.LastLevelCacheIndex,
                NumaNodeIndex: first.NumaNodeIndex,
                ClusterNumber: clusterNumber,
                LogicalProcessors: [.. sets.Select(s => new LogicalProcessor(
                    new LogicalProcessorRef(s.Group, s.LogicalProcessorIndex), s.Id, s.Flags, s.SchedulingClass))]));
        }

        var clusters = l2Clusters
            .Select((c, i) => new CoreCluster(
                i,
                c.SizeBytes,
                [.. cores.Where(core => core.ClusterNumber == i).Select(core => core.Number)]))
            .ToList();

        return new CpuTopology(snapshot.ProcessorName, cores, clusters, isHybrid);
    }

    private static CoreKind KindOf(byte efficiencyClass, List<byte> classes)
    {
        if (classes.Count == 1)
        {
            return CoreKind.Uniform;
        }

        if (efficiencyClass == classes[^1])
        {
            return CoreKind.Performance;
        }

        return efficiencyClass == classes[0] ? CoreKind.Efficiency : CoreKind.Intermediate;
    }

    private static List<(long SizeBytes, HashSet<LogicalProcessorRef> Processors)> BuildL2Clusters(
        IReadOnlyList<CacheEntry> caches) =>
        caches
            .Where(c => c.Level == 2 && c.Kind is CacheKind.Unified or CacheKind.Data)
            .Where(c => c.Processors.Count > 0)
            .GroupBy(c => string.Join(',', c.Processors.Order()))
            .Select(g => g.First())
            .OrderBy(c => c.Processors.Min())
            .Select(c => (c.SizeBytes, c.Processors.ToHashSet()))
            .ToList();

    private static void Validate(TopologySnapshot snapshot)
    {
        if (snapshot.SchemaVersion != TopologySnapshot.CurrentSchemaVersion)
        {
            throw new TopologyException(
                $"Snapshot schema version {snapshot.SchemaVersion} is not supported (expected {TopologySnapshot.CurrentSchemaVersion}).");
        }

        if (snapshot.CpuSets is null || snapshot.CpuSets.Count == 0)
        {
            throw new TopologyException("The snapshot has no CPU Sets.");
        }

        var duplicateId = snapshot.CpuSets.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicateId is not null)
        {
            throw new TopologyException($"CPU Set ID 0x{duplicateId.Key:X} appears more than once.");
        }

        var duplicateLp = snapshot.CpuSets
            .GroupBy(s => new LogicalProcessorRef(s.Group, s.LogicalProcessorIndex))
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateLp is not null)
        {
            throw new TopologyException($"Logical processor {duplicateLp.Key} appears more than once.");
        }
    }
}
