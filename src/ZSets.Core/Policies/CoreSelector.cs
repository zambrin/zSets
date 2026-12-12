using ZSets.Core.Topology;

namespace ZSets.Core.Policies;

/// <summary>Turns the core rules of a profile into concrete cores and logical processors for one topology.</summary>
public static class CoreSelector
{
    /// <summary>Selects the game's cores.</summary>
    /// <param name="topology">CPU topology.</param>
    /// <param name="rules">The profile's game core rules.</param>
    /// <returns>The game's assignment.</returns>
    /// <exception cref="PolicyException">The rules do not fit this CPU.</exception>
    public static CoreAssignment SelectGame(CpuTopology topology, GameCores rules)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(rules);

        var cores = new List<PhysicalCore>();
        var threads = new List<LogicalProcessor>();

        if (rules.PerformanceCores)
        {
            if (!topology.IsHybrid)
            {
                throw new PolicyException(
                    "The profile asks for P-cores, but this CPU is not hybrid (every core reports the same efficiency class). " +
                    "Profiles for multi-CCD CPUs are not supported yet.");
            }

            foreach (var core in topology.CoresOf(CoreKind.Performance))
            {
                cores.Add(core);
                if (rules.Smt == SmtUse.OneThreadPerCore)
                {
                    threads.Add(core.Primary);
                }
                else
                {
                    threads.AddRange(core.LogicalProcessors);
                }
            }
        }

        if (rules.EfficiencyClusters > 0)
        {
            var clusters = EfficiencyClusters(topology);
            if (clusters.Count < rules.EfficiencyClusters)
            {
                throw new PolicyException(
                    $"The profile gives the game {rules.EfficiencyClusters} E-core cluster(s), but this CPU has {clusters.Count}.");
            }

            foreach (var cluster in clusters.Take(rules.EfficiencyClusters))
            {
                foreach (var core in CoresOf(topology, cluster))
                {
                    cores.Add(core);
                    threads.AddRange(core.LogicalProcessors);
                }
            }
        }

        if (rules.SkipFirstCore)
        {
            var first = topology.Cores.MinBy(c => c.LogicalProcessors.Min(lp => lp.Ref));
            if (first is not null)
            {
                cores.RemoveAll(c => c.Number == first.Number);
                threads.RemoveAll(lp => first.LogicalProcessors.Contains(lp));
            }
        }

        if (threads.Count == 0)
        {
            throw new PolicyException("The profile gives the game no cores.");
        }

        return new CoreAssignment(Ordered(cores), [.. threads.OrderBy(lp => lp.Ref)]);
    }

    /// <summary>
    /// Selects the background cores: cores the game does not use at all (so SMT siblings of game cores stay out), never
    /// the preferred (favored) cores, optionally narrowed to the last E-core clusters.
    /// </summary>
    /// <param name="topology">CPU topology.</param>
    /// <param name="game">The game's assignment.</param>
    /// <param name="rules">The profile's background rules.</param>
    /// <returns>The background assignment.</returns>
    /// <exception cref="PolicyException">Nothing is left for the background.</exception>
    public static CoreAssignment SelectBackground(CpuTopology topology, CoreAssignment game, BackgroundRules rules)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(rules);

        var gameCores = game.Cores.Select(c => c.Number).ToHashSet();
        var preferred = TopologyReport.PreferredCores(topology).Select(c => c.Number).ToHashSet();
        var free = topology.Cores.Where(c => !gameCores.Contains(c.Number) && !preferred.Contains(c.Number)).ToList();

        List<PhysicalCore> chosen;
        if (rules.EfficiencyClusters is { } wanted)
        {
            var freeNumbers = free.Select(c => c.Number).ToHashSet();
            var freeClusters = EfficiencyClusters(topology)
                .Where(cl => cl.CoreNumbers.All(freeNumbers.Contains))
                .ToList();
            if (freeClusters.Count < wanted)
            {
                throw new PolicyException(
                    $"The profile puts the background on {wanted} E-core cluster(s), but only {freeClusters.Count} are free of the game.");
            }

            chosen = [.. freeClusters.Skip(freeClusters.Count - wanted).SelectMany(cl => CoresOf(topology, cl))];
        }
        else
        {
            chosen = free;
        }

        if (chosen.Count == 0)
        {
            throw new PolicyException("No core is left for background processes: the game uses every core that is not a preferred core.");
        }

        var background = new CoreAssignment(Ordered(chosen), [.. chosen.SelectMany(c => c.LogicalProcessors).OrderBy(lp => lp.Ref)]);
        EnsureDisjoint(game, background);
        return background;
    }

    /// <summary>E-core clusters (L2 clusters made only of efficiency cores), in order.</summary>
    /// <param name="topology">CPU topology.</param>
    /// <returns>The clusters.</returns>
    public static IReadOnlyList<CoreCluster> EfficiencyClusters(CpuTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        return [.. topology.Clusters
            .Where(cl => cl.CoreNumbers.Count > 0 && cl.CoreNumbers.All(n => topology.Cores[n].Kind == CoreKind.Efficiency))
            .OrderBy(cl => cl.Number)];
    }

    private static IEnumerable<PhysicalCore> CoresOf(CpuTopology topology, CoreCluster cluster) =>
        cluster.CoreNumbers.Select(n => topology.Cores[n]);

    private static List<PhysicalCore> Ordered(IEnumerable<PhysicalCore> cores) =>
        [.. cores.DistinctBy(c => c.Number).OrderBy(c => c.Number)];

    private static void EnsureDisjoint(CoreAssignment game, CoreAssignment background)
    {
        var shared = game.Cores.Select(c => c.Number).Intersect(background.Cores.Select(c => c.Number)).ToList();
        if (shared.Count > 0)
        {
            throw new InvalidOperationException($"Bug: game and background share cores {string.Join(", ", shared)}.");
        }
    }
}
