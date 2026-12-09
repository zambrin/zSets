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

    [Fact]
    public void I7_14700K_preferred_cores_are_P4_and_P5()
    {
        var topology = TopologyBuilder.Build(Fixtures.I7_14700K());
        Assert.Equal([4, 5], TopologyReport.PreferredCores(topology).Select(c => c.Number));
        Assert.Contains("Preferred cores (highest scheduling class): P4, P5", TopologyReport.Format(topology), StringComparison.Ordinal);
    }

    [Fact]
    public void Uniform_scheduling_class_reports_no_preferred_cores()
    {
        Assert.Empty(TopologyReport.PreferredCores(TopologyBuilder.Build(Fixtures.Uniform(4))));
    }

    [Fact]
    public void State_column_shows_each_thread_when_SMT_siblings_differ()
    {
        var text = TopologyReport.Format(TopologyBuilder.Build(Fixtures.I7_14700K()));
        var p1 = text.Split('\n').Single(l => l.StartsWith("P1 ", StringComparison.Ordinal));
        Assert.EndsWith("2:Parked", p1.TrimEnd(), StringComparison.Ordinal);
        var p0 = text.Split('\n').Single(l => l.StartsWith("P0 ", StringComparison.Ordinal));
        Assert.EndsWith(" Parked", p0.TrimEnd(), StringComparison.Ordinal);
    }
}
