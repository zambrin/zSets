using ZSets.App.ViewModels;
using ZSets.Core.Topology;

namespace ZSets.App.Tests;

public sealed class CoreMapTests
{
    [Fact]
    public void A_hybrid_CPU_is_grouped_performance_then_efficiency()
    {
        var map = CoreMap.Build(TestData.I7_14700K(), new Dictionary<LogicalProcessorRef, double>(), new HashSet<uint>(), new HashSet<uint>());

        Assert.Equal(["Performance cores", "Efficiency cores"], map.Select(g => g.Title));
        Assert.Equal(8, map[0].Tiles.Count);
        Assert.Equal(12, map[1].Tiles.Count);
        Assert.All(map[0].Tiles, t => Assert.Equal(2, t.Threads));
    }

    [Fact]
    public void A_tile_averages_the_load_of_its_threads()
    {
        var topology = TestData.I7_14700K();
        var first = topology.CpuSets[0];
        var sibling = topology.CpuSets.First(s => s.CoreIndex == first.CoreIndex && s.Id != first.Id);
        var loads = new Dictionary<LogicalProcessorRef, double>
        {
            [new(first.Group, first.LogicalProcessorIndex)] = 80,
            [new(sibling.Group, sibling.LogicalProcessorIndex)] = 20,
        };

        var tile = CoreMap.Build(topology, loads, new HashSet<uint>(), new HashSet<uint>())[0].Tiles[0];

        Assert.Equal(50, tile.Load);
    }

    [Fact]
    public void Owner_is_the_game_then_apps_then_other()
    {
        var topology = TestData.I7_14700K();
        var core0 = topology.CpuSets[0].Id;
        var eCore = topology.CpuSets.First(s => s.EfficiencyClass == 0).Id;

        var map = CoreMap.Build(topology, new Dictionary<LogicalProcessorRef, double>(), new HashSet<uint> { core0 }, new HashSet<uint> { core0, eCore });

        Assert.Equal(CoreOwner.Game, map[0].Tiles[0].Owner);
        Assert.Equal(CoreOwner.Other, map[0].Tiles[1].Owner);
        Assert.Equal(CoreOwner.Apps, map[1].Tiles[0].Owner);
    }

    [Fact]
    public void A_uniform_CPU_with_two_caches_is_grouped_by_cache()
    {
        var map = CoreMap.Build(Uniform(16, 2), new Dictionary<LogicalProcessorRef, double>(), new HashSet<uint>(), new HashSet<uint>());

        Assert.Equal(["Cache group 1", "Cache group 2"], map.Select(g => g.Title));
        Assert.Equal(8, map[1].Tiles.Count);
    }

    [Fact]
    public void A_uniform_CPU_with_one_cache_is_one_group()
    {
        var map = CoreMap.Build(Uniform(6, 1), new Dictionary<LogicalProcessorRef, double>(), new HashSet<uint>(), new HashSet<uint>());

        Assert.Equal("Cores", Assert.Single(map).Title);
    }

    private static TopologySnapshot Uniform(int cores, int llcDomains)
    {
        var sets = new List<CpuSetEntry>();
        var caches = new List<CacheEntry>();
        var coresPerLlc = cores / llcDomains;
        for (var c = 0; c < cores; c++)
        {
            var a = (byte)(2 * c);
            var b = (byte)(2 * c + 1);
            var llc = (byte)(c / coresPerLlc * coresPerLlc * 2);
            sets.Add(new CpuSetEntry((uint)(0x100 + a), 0, a, a, llc, 0, 0, CpuSetState.None, 0));
            sets.Add(new CpuSetEntry((uint)(0x100 + b), 0, b, a, llc, 0, 0, CpuSetState.None, 0));
            caches.Add(new CacheEntry(2, CacheKind.Unified, 1 << 20, 64, 8, [new(0, a), new(0, b)]));
        }

        for (var d = 0; d < llcDomains; d++)
        {
            var first = d * coresPerLlc * 2;
            caches.Add(new CacheEntry(3, CacheKind.Unified, 32 << 20, 64, 16,
                [.. Enumerable.Range(first, coresPerLlc * 2).Select(i => new LogicalProcessorRef(0, (byte)i))]));
        }

        return new TopologySnapshot(TopologySnapshot.CurrentSchemaVersion, "synthesized", "Test CPU", DateTimeOffset.UnixEpoch, sets, caches);
    }
}
