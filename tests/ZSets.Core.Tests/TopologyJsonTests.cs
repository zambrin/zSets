using ZSets.Core.Topology;

namespace ZSets.Core.Tests;

public sealed class TopologyJsonTests
{
    [Fact]
    public void Snapshot_round_trips_through_json()
    {
        var original = Fixtures.I7_14700K();
        var copy = TopologyJson.Deserialize(TopologyJson.Serialize(original));
        Assert.Equal(original.CpuSets, copy.CpuSets);
        Assert.Equal(original.Caches.Count, copy.Caches.Count);
        Assert.Equal(original.Caches[^1].Processors, copy.Caches[^1].Processors);
        Assert.Equal(original.ProcessorName, copy.ProcessorName);
    }

    [Fact]
    public void Flags_are_written_as_names()
    {
        var s = Fixtures.Uniform(1);
        var sets = s.CpuSets.Select(c => c with { Flags = CpuSetState.Parked | CpuSetState.Allocated }).ToList();
        var json = TopologyJson.Serialize(s with { CpuSets = sets });
        Assert.Contains("\"Parked, Allocated\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_json_raises_topology_exception()
    {
        Assert.Throws<TopologyException>(() => TopologyJson.Deserialize("{ not json"));
    }
}
