using ZSets.Core.Topology;

namespace ZSets.Core.Tests;

public sealed class TopologyReportTests
{
    [Fact]
    public void Core_map_matches_Coreinfo_output_for_i7_14700K()
    {
        var topology = TopologyBuilder.Build(Fixtures.I7_14700K());
        var expected = File.ReadAllLines(Fixtures.PathOf("i7-14700K.coreinfo-map.txt"))
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal(expected, TopologyReport.CoreMap(topology));
    }

    [Fact]
    public void Report_lists_summary_and_shared_clusters()
    {
        var text = TopologyReport.Format(TopologyBuilder.Build(Fixtures.I7_14700K()));
        Assert.Contains("Logical processors: 28 | Physical cores: 20", text, StringComparison.Ordinal);
        Assert.Contains("8 Performance with SMT, 12 Efficiency", text, StringComparison.Ordinal);
        Assert.Contains("L2#8: 4 MB, Efficiency cores E8, E9, E10, E11 (logical 16, 17, 18, 19)", text, StringComparison.Ordinal);
    }
}
