using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Tests.Policies;
using static ZSets.Core.Tests.Policies.ChainFixtures;

namespace ZSets.Core.Tests.Applying;

public sealed class ChainReleaseTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly JournalSession _journal;
    private readonly Applier _applier;

    public ChainReleaseTests()
    {
        foreach (var p in ChainFixtures.Desktop())
        {
            _control.Add(p.Id, created: 10_000 + p.Id);
        }

        _journal = JournalSession.Start(_store, "test", 42, TimeProvider.System);
        _applier = new Applier(_control, _journal, TimeProvider.System);
    }

    private static Profile Profile(PolicyKind policy, params string[] launchers)
    {
        var profile = PolicyFixtures.Profile(policy);
        profile.Chain = new ChainRules { Launchers = launchers };
        return profile;
    }

    private (IReadOnlyList<RestoreOutcome> Released, IReadOnlyList<ActionOutcome> Applied) Pass(Profile profile, IReadOnlyList<ProcessInfo> processes)
    {
        var plan = PolicyEngine.Plan(PolicyFixtures.I7, profile, processes, PolicyFixtures.Session);
        var released = _applier.Release(plan, processes.Select(p => p.Id));
        var applied = _applier.Apply(plan, processes.Select(p => p.Id));
        return (released, applied);
    }

    [Fact]
    public void Steam_is_restored_as_soon_as_the_game_exits()
    {
        var profile = Profile(PolicyKind.Game);
        _control[Steam.Id].CpuSets = [0x110]; // something the user set before
        Pass(profile, ChainFixtures.Desktop());
        Assert.Equal(16, _control[Steam.Id].CpuSets.Count);

        // The game and its child exit; Steam and its helpers keep running.
        _control[Cs2.Id].Exited = true;
        _control[Cs2Child.Id].Exited = true;
        var (released, applied) = Pass(profile, ChainFixtures.Desktop(withGame: false));

        Assert.Equal(3, released.Count);
        Assert.All(released, r => Assert.Equal(RestoreStatus.Restored, r.Status));
        Assert.Empty(applied);
        Assert.Equal([0x110u], _control[Steam.Id].CpuSets);
        Assert.Empty(_control[WebHelper.Id].CpuSets);
        // Only the exited game's entries are left, for the final restore.
        Assert.Equal([Cs2.Id, Cs2Child.Id], _journal.Entries.OfType<ProcessJournalEntry>().Select(e => e.ProcessId).Order());
    }

    [Fact]
    public void Nothing_is_released_while_the_chain_holds()
    {
        var profile = Profile(PolicyKind.InverseAndGame);
        Pass(profile, ChainFixtures.Desktop());
        var count = _journal.Entries.Count;

        var (released, applied) = Pass(profile, ChainFixtures.Desktop());

        Assert.Empty(released);
        Assert.Empty(applied);
        Assert.Equal(count, _journal.Entries.Count);
    }

    [Fact]
    public void A_background_process_that_joins_the_chain_is_released_under_Inverse()
    {
        // A store zSets does not know by default: its helper is plain background until the game starts under it.
        var store = new ProcessInfo(6500, "MyStore.exe", PolicyFixtures.Session, Explorer.Id, 1500);
        var helper = new ProcessInfo(6510, "MyStoreHelper.exe", PolicyFixtures.Session, store.Id, 1600);
        var game = Cs2 with { ParentId = store.Id };
        _control.Add(store.Id, 20_000);
        _control.Add(helper.Id, 20_001);
        List<ProcessInfo> before = [.. ChainFixtures.Desktop(withGame: false), store, helper];
        List<ProcessInfo> after = [.. before, game, Cs2Child];
        var profile = Profile(PolicyKind.Inverse, "MyStore");

        Pass(profile, before);
        Assert.Equal(PriorityClass.BelowNormal, _control[helper.Id].Priority);
        Assert.True(_control[helper.Id].Throttling.EcoQoS);

        var (released, applied) = Pass(profile, after);

        Assert.Equal(6, released.Count); // store and helper: CPU Set, EcoQoS, priority each
        Assert.Empty(applied);
        Assert.Empty(_control[helper.Id].CpuSets);
        Assert.False(_control[helper.Id].Throttling.EcoQoS);
        Assert.Equal(PriorityClass.Normal, _control[helper.Id].Priority);
        Assert.DoesNotContain(_journal.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId is 6500 or 6510);
    }

    [Fact]
    public void A_process_that_changes_side_is_applied_again_for_the_new_side()
    {
        // Mixed: a store helper is background first, then joins the chain and moves to the game cores.
        var store = new ProcessInfo(6500, "MyStore.exe", PolicyFixtures.Session, Explorer.Id, 1500);
        var game = Cs2 with { ParentId = store.Id };
        _control.Add(store.Id, 20_000);
        List<ProcessInfo> before = [.. ChainFixtures.Desktop(withGame: false), store];
        List<ProcessInfo> after = [.. before, game];
        var profile = Profile(PolicyKind.InverseAndGame, "MyStore");

        Pass(profile, before);
        Assert.Equal(12, _control[store.Id].CpuSets.Count);

        var (released, applied) = Pass(profile, after);

        Assert.Equal(3, released.Count);
        Assert.Contains(applied, o => o.Action.Process.Id == store.Id && o.Status == ActionStatus.Applied);
        Assert.Equal(16, _control[store.Id].CpuSets.Count);
        Assert.Equal(PriorityClass.Normal, _control[store.Id].Priority);
        var entry = Assert.Single(_journal.Entries.OfType<CpuSetsEntry>(), e => e.ProcessId == store.Id);
        Assert.Equal(PlanSide.Game, entry.Side);
        Assert.Empty(entry.Previous);
    }

    [Fact]
    public void Final_restore_after_releases_leaves_no_residue()
    {
        var profile = Profile(PolicyKind.InverseAndGame);
        var before = ChainFixtures.Desktop().ToDictionary(p => p.Id, p => _control[p.Id].Snapshot());
        Pass(profile, ChainFixtures.Desktop(withGame: false));
        Pass(profile, ChainFixtures.Desktop());
        Pass(profile, ChainFixtures.Desktop(withGame: false));

        Restorer.Restore(_control, _journal);

        foreach (var (pid, was) in before)
        {
            Assert.Equal(was.CpuSets, _control[pid].CpuSets);
            Assert.Equal(was.Throttling, _control[pid].Throttling);
            Assert.Equal(was.Priority, _control[pid].Priority);
        }

        Assert.Null(_store.Current);
    }
}
