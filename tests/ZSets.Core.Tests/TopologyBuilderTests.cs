using ZSets.Core.Topology;

namespace ZSets.Core.Tests;

public sealed class TopologyBuilderTests
{
    private static readonly CpuTopology I7 = TopologyBuilder.Build(Fixtures.I7_14700K());

    [Fact]
    public void I7_14700K_has_28_logical_processors_and_20_cores()
    {
        Assert.Equal(28, I7.LogicalProcessors.Count);
        Assert.Equal(20, I7.Cores.Count);
        Assert.True(I7.IsHybrid);
        Assert.Single(I7.Groups);
        Assert.Single(I7.LastLevelCacheDomains);
    }

    [Fact]
    public void I7_14700K_has_8_P_cores_with_SMT_on_logical_0_to_15()
    {
        var p = I7.CoresOf(CoreKind.Performance).ToList();
        Assert.Equal(8, p.Count);
        Assert.All(p, core => Assert.True(core.HasSmt));
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(i, p[i].Number);
            Assert.Equal([2 * i, 2 * i + 1], p[i].LogicalProcessors.Select(lp => (int)lp.Ref.Index));
        }
    }

    [Fact]
    public void I7_14700K_has_12_E_cores_without_SMT_on_logical_16_to_27()
    {
        var e = I7.CoresOf(CoreKind.Efficiency).ToList();
        Assert.Equal(12, e.Count);
        Assert.All(e, core => Assert.False(core.HasSmt));
        Assert.Equal(Enumerable.Range(16, 12), e.Select(core => (int)core.Primary.Ref.Index));
    }

    [Fact]
    public void I7_14700K_E_cores_form_three_clusters_of_four_sharing_4MB_L2()
    {
        var shared = I7.Clusters.Where(c => c.CoreNumbers.Count > 1).ToList();
        Assert.Equal(3, shared.Count);
        Assert.Equal([8, 9, 10, 11], shared[0].CoreNumbers);
        Assert.Equal([12, 13, 14, 15], shared[1].CoreNumbers);
        Assert.Equal([16, 17, 18, 19], shared[2].CoreNumbers);
        Assert.All(shared, c => Assert.Equal(4L << 20, c.L2SizeBytes));
    }

    [Fact]
    public void I7_14700K_each_P_core_has_its_own_2MB_L2()
    {
        foreach (var core in I7.CoresOf(CoreKind.Performance))
        {
            var cluster = I7.Clusters[core.ClusterNumber];
            Assert.Equal([core.Number], cluster.CoreNumbers);
            Assert.Equal(2L << 20, cluster.L2SizeBytes);
        }
    }

    [Fact]
    public void CPU_Set_IDs_are_kept_separate_from_logical_indexes()
    {
        Assert.Equal(0x100u, I7.LogicalProcessors[0].CpuSetId);
        Assert.Equal(0x11Bu, I7.LogicalProcessors[27].CpuSetId);
    }

    [Fact]
    public void I7_14700K_fixture_is_a_real_capture_with_parked_cores()
    {
        var snapshot = Fixtures.I7_14700K();
        Assert.StartsWith("GetSystemCpuSetInformation", snapshot.Source, StringComparison.Ordinal);
        Assert.Contains(I7.LogicalProcessors, lp => lp.Flags.HasFlag(CpuSetState.Parked));
    }

    [Fact]
    public void Uniform_CPU_is_not_hybrid()
    {
        var t = TopologyBuilder.Build(Fixtures.Uniform(8));
        Assert.False(t.IsHybrid);
        Assert.All(t.Cores, c => Assert.Equal(CoreKind.Uniform, c.Kind));
        Assert.Equal(16, t.LogicalProcessors.Count);
    }

    [Fact]
    public void Dual_CCD_CPU_has_two_last_level_cache_domains()
    {
        var t = TopologyBuilder.Build(Fixtures.Uniform(16, llcDomains: 2));
        Assert.Equal(2, t.LastLevelCacheDomains.Count);
        Assert.Equal(8, t.Cores.Count(c => c.LastLevelCacheIndex == t.LastLevelCacheDomains[0]));
        Assert.Equal(8, t.Cores.Count(c => c.LastLevelCacheIndex == t.LastLevelCacheDomains[1]));
    }

    [Fact]
    public void Three_efficiency_classes_map_to_performance_intermediate_and_efficiency()
    {
        var s = Fixtures.Uniform(3);
        byte[] classes = [2, 1, 0];
        var sets = s.CpuSets.Select(c => c with { EfficiencyClass = classes[c.CoreIndex / 2] }).ToList();
        var t = TopologyBuilder.Build(s with { CpuSets = sets });
        Assert.Equal([CoreKind.Performance, CoreKind.Intermediate, CoreKind.Efficiency], t.Cores.Select(c => c.Kind));
    }

    [Fact]
    public void Missing_cache_data_leaves_cluster_unknown()
    {
        var t = TopologyBuilder.Build(Fixtures.I7_14700K() with { Caches = [] });
        Assert.All(t.Cores, c => Assert.Equal(-1, c.ClusterNumber));
        Assert.Empty(t.Clusters);
    }

    [Fact]
    public void Empty_snapshot_is_rejected()
    {
        var s = Fixtures.Uniform(1) with { CpuSets = [] };
        Assert.Throws<TopologyException>(() => TopologyBuilder.Build(s));
    }

    [Fact]
    public void Duplicate_CPU_Set_ID_is_rejected()
    {
        var s = Fixtures.Uniform(2);
        var sets = s.CpuSets.Select(c => c with { Id = 0x100 }).ToList();
        Assert.Throws<TopologyException>(() => TopologyBuilder.Build(s with { CpuSets = sets }));
    }

    [Fact]
    public void Core_with_mixed_efficiency_classes_is_rejected()
    {
        var s = Fixtures.Uniform(1);
        var sets = s.CpuSets.Select(c => c with { EfficiencyClass = (byte)c.LogicalProcessorIndex }).ToList();
        Assert.Throws<TopologyException>(() => TopologyBuilder.Build(s with { CpuSets = sets }));
    }

    [Fact]
    public void Unknown_schema_version_is_rejected()
    {
        var s = Fixtures.Uniform(1) with { SchemaVersion = 99 };
        Assert.Throws<TopologyException>(() => TopologyBuilder.Build(s));
    }
}
