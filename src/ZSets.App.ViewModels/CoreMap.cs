using ZSets.Core.Topology;

namespace ZSets.App.ViewModels;

/// <summary>Who a core belongs to on the core map.</summary>
public enum CoreOwner
{
    /// <summary>Nobody in particular: Windows schedules anything there.</summary>
    Other,

    /// <summary>The running game's cores.</summary>
    Game,

    /// <summary>Cores of a Process Sets rule.</summary>
    Apps,
}

/// <summary>One physical core on the map.</summary>
/// <param name="Number">Core number, from 0.</param>
/// <param name="Kind">Performance, efficiency or uniform.</param>
/// <param name="Threads">Logical processors of the core.</param>
/// <param name="Load">Average load of its threads, 0 to 100.</param>
/// <param name="Owner">Who it belongs to.</param>
public sealed record CoreTile(int Number, CoreKind Kind, int Threads, double Load, CoreOwner Owner);

/// <summary>Cores shown together: by kind on a hybrid CPU, by last-level cache on a multi-CCD CPU.</summary>
/// <param name="Title">Group heading.</param>
/// <param name="Tiles">Its cores.</param>
public sealed record CoreGroup(string Title, IReadOnlyList<CoreTile> Tiles);

/// <summary>Builds the Home core map (ui-design.md "Core map").</summary>
public static class CoreMap
{
    /// <summary>Groups the cores and fills each tile with load and owner.</summary>
    /// <param name="topology">The CPU as the service read it.</param>
    /// <param name="loads">Latest load per logical processor; missing ones count as idle.</param>
    /// <param name="game">CPU Set ids of the running game.</param>
    /// <param name="apps">CPU Set ids of Process Sets rules.</param>
    /// <returns>Groups in display order.</returns>
    public static IReadOnlyList<CoreGroup> Build(TopologySnapshot topology, IReadOnlyDictionary<LogicalProcessorRef, double> loads, IReadOnlySet<uint> game, IReadOnlySet<uint> apps)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(apps);
        var cores = TopologyBuilder.Build(topology).Cores;

        CoreTile Tile(PhysicalCore core)
        {
            var lps = core.LogicalProcessors;
            var load = lps.Count == 0 ? 0 : lps.Average(lp => loads.TryGetValue(lp.Ref, out var l) ? l : 0);
            var owner = lps.Any(lp => game.Contains(lp.CpuSetId)) ? CoreOwner.Game
                : lps.Any(lp => apps.Contains(lp.CpuSetId)) ? CoreOwner.Apps
                : CoreOwner.Other;
            return new CoreTile(core.Number, core.Kind, lps.Count, load, owner);
        }

        if (cores.Any(c => c.Kind != CoreKind.Uniform))
        {
            return
            [
                .. new[] { (CoreKind.Performance, "Performance cores"), (CoreKind.Intermediate, "Middle cores"), (CoreKind.Efficiency, "Efficiency cores") }
                    .Select(k => new CoreGroup(k.Item2, [.. cores.Where(c => c.Kind == k.Item1).Select(Tile)]))
                    .Where(g => g.Tiles.Count > 0),
            ];
        }

        var caches = cores.GroupBy(c => c.LastLevelCacheIndex).ToList();
        return caches.Count == 1
            ? [new CoreGroup("Cores", [.. cores.Select(Tile)])]
            : [.. caches.Select((g, i) => new CoreGroup($"Cache group {i + 1}", [.. g.Select(Tile)]))];
    }
}
