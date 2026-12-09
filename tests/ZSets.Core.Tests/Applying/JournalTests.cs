using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Tests.Applying;

public sealed class JournalTests
{
    private static Journal Sample() => new()
    {
        Profile = "cs2-inverse",
        StartedAtUtc = new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero),
        OwnerProcessId = 4242,
        Entries =
        [
            new CpuSetsEntry { ProcessId = 1, CreationTime = 133_000_000_000_000_000, ProcessName = "cs2.exe", Side = PlanSide.Game, Previous = [], Applied = [0x100, 0x101] },
            new EcoQoSEntry { ProcessId = 2, CreationTime = 2, ProcessName = "chrome.exe", Side = PlanSide.Background, Previous = new(4, 0), Applied = new(5, 1) },
            new PriorityEntry { ProcessId = 2, CreationTime = 2, ProcessName = "chrome.exe", Side = PlanSide.Background, Previous = PriorityClass.Normal, Applied = PriorityClass.BelowNormal },
        ],
    };

    [Fact]
    public void Round_trips_every_entry_kind()
    {
        var json = JournalJson.Serialize(Sample());
        var back = JournalJson.Deserialize(json);

        Assert.Contains("\"kind\": \"cpuSets\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"ecoQoS\"", json, StringComparison.Ordinal);
        Assert.Contains("\"previous\": \"Normal\"", json, StringComparison.Ordinal);
        Assert.Equal(3, back.Entries.Count);
        var cpu = Assert.IsType<CpuSetsEntry>(back.Entries[0]);
        Assert.Equal([0x100u, 0x101u], cpu.Applied);
        Assert.Equal(133_000_000_000_000_000, cpu.CreationTime);
        Assert.Equal(new PowerThrottlingState(5, 1), Assert.IsType<EcoQoSEntry>(back.Entries[1]).Applied);
        Assert.Equal(PriorityClass.BelowNormal, Assert.IsType<PriorityEntry>(back.Entries[2]).Applied);
        Assert.Equal(4242, back.OwnerProcessId);
    }

    [Fact]
    public void Rejects_another_schema_version()
    {
        var json = JournalJson.Serialize(Sample() with { SchemaVersion = 2 });

        var ex = Assert.Throws<JournalException>(() => JournalJson.Deserialize(json));
        Assert.Contains("schema version 2", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_unknown_members_and_kinds()
    {
        var json = JournalJson.Serialize(Sample());

        Assert.Throws<JournalException>(() => JournalJson.Deserialize(json.Replace("\"ownerProcessId\"", "\"owner\"", StringComparison.Ordinal)));
        Assert.Throws<JournalException>(() => JournalJson.Deserialize(json.Replace("\"cpuSets\"", "\"powerPlan\"", StringComparison.Ordinal)));
        Assert.Throws<JournalException>(() => JournalJson.Deserialize("{"));
    }

    [Fact]
    public void File_store_saves_atomically_and_deletes()
    {
        var dir = Directory.CreateTempSubdirectory("zsets-journal-");
        try
        {
            var store = new FileJournalStore(Path.Combine(dir.FullName, "state", "journal.json"));
            Assert.Null(store.Load());

            store.Save(Sample());

            Assert.Equal(3, store.Load()!.Entries.Count);
            Assert.False(File.Exists(store.Path + ".tmp"));
            store.Save(Sample() with { Entries = [] });
            Assert.Empty(store.Load()!.Entries);

            store.Delete();
            Assert.Null(store.Load());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_session_survives_a_crash()
    {
        var store = new MemoryJournalStore();
        var session = JournalSession.Start(store, "cs2-game", 1, TimeProvider.System);
        Assert.Null(store.Current); // nothing on disk until the first change

        session.Add(Sample().Entries[0]);

        // A new zsets process (after a crash) finds the change.
        var reopened = JournalSession.Open(store)!;
        Assert.Equal("cs2-game", reopened.Profile);
        Assert.Single(reopened.Entries);
    }

    [Fact]
    public void Report_describes_entries()
    {
        var text = ApplyReport.Describe(Sample().Entries[0]);

        Assert.Contains("cs2.exe", text, StringComparison.Ordinal);
        Assert.Contains("none → 2 (0x100, 0x101)", text, StringComparison.Ordinal);
        Assert.Contains("EcoQoS control 0x4 state 0x0 → on", ApplyReport.Describe(Sample().Entries[1]), StringComparison.Ordinal);
        Assert.Contains("priority Normal → BelowNormal", ApplyReport.Describe(Sample().Entries[2]), StringComparison.Ordinal);
    }
}
