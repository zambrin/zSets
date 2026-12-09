using ZSets.Core.Topology;

namespace ZSets.Core.Tests;

internal static class Fixtures
{
    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static TopologySnapshot Load(string name) => TopologyJson.Deserialize(File.ReadAllText(PathOf(name)));

    public static TopologySnapshot I7_14700K() => Load("i7-14700K.json");

    /// <summary>Classic CPU: <paramref name="cores"/> identical cores, two threads each, one L3.</summary>
    public static TopologySnapshot Uniform(int cores, int llcDomains = 1)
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
