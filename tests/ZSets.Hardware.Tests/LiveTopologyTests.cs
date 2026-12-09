using ZSets.Core.Topology;
using ZSets.Win32;

namespace ZSets.Hardware.Tests;

/// <summary>
/// Tests that read the real machine. They are skipped unless ZSETS_HARDWARE_TESTS=1, because the
/// GitHub runner is a VM without a hybrid CPU. Set ZSETS_EXPECT_FIXTURE to a fixture name
/// (for example i7-14700K) to also check that the machine matches that fixture.
/// </summary>
public sealed class LiveTopologyTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("ZSETS_HARDWARE_TESTS") == "1";

    [Fact]
    public void Live_snapshot_builds_and_covers_every_logical_processor()
    {
        Assert.SkipUnless(Enabled, "Set ZSETS_HARDWARE_TESTS=1 to run hardware tests.");

        var topology = TopologyBuilder.Build(TopologyReader.Capture());

        Assert.Equal(Environment.ProcessorCount, topology.LogicalProcessors.Count);
        Assert.NotEmpty(topology.Clusters);
        Assert.All(topology.Cores, c => Assert.True(c.ClusterNumber >= 0, $"Core {c.Number} has no L2 cluster."));
    }

    [Fact]
    public void Live_topology_matches_the_expected_fixture()
    {
        var fixture = Environment.GetEnvironmentVariable("ZSETS_EXPECT_FIXTURE");
        Assert.SkipUnless(Enabled && !string.IsNullOrEmpty(fixture), "Set ZSETS_HARDWARE_TESTS=1 and ZSETS_EXPECT_FIXTURE.");

        var expected = TopologyBuilder.Build(TopologyJson.Deserialize(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture + ".json"))));
        var live = TopologyBuilder.Build(TopologyReader.Capture());

        Assert.Equal(Shape(expected), Shape(live));
        Assert.Equal(TopologyReport.CoreMap(expected), TopologyReport.CoreMap(live));
    }

    private static List<string> Shape(CpuTopology t) =>
        [.. t.Cores.Select(c => $"{c.Kind}|{string.Join(',', c.LogicalProcessors.Select(lp => lp.Ref))}|{t.Clusters[c.ClusterNumber].CoreNumbers.Count}")];
}
