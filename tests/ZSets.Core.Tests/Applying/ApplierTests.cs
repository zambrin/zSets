using ZSets.Core.Applying;
using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Applying;

public sealed class ApplierTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly TimeProvider _time = TimeProvider.System;

    private static readonly IReadOnlyList<ProcessInfo> Processes = Desktop();

    public ApplierTests()
    {
        foreach (var p in Processes)
        {
            _control.Add(p.Id, created: 10_000 + p.Id);
        }
    }

    private JournalSession Journal { get; set; } = null!;

    private IReadOnlyList<ActionOutcome> Apply(PolicyKind policy, BackgroundRules? background = null)
    {
        Journal = JournalSession.Start(_store, "test", 42, _time);
        var applier = new Applier(_control, Journal, _time);
        return applier.Apply(Plan(Profile(policy, background: background)), Processes.Select(p => p.Id));
    }

    private Dictionary<int, FakeProcess> State() => Processes.ToDictionary(p => p.Id, p => _control[p.Id].Snapshot());

    private static void AssertSameState(Dictionary<int, FakeProcess> expected, Dictionary<int, FakeProcess> actual)
    {
        foreach (var (pid, before) in expected)
        {
            var after = actual[pid];
            Assert.Equal(before.CpuSets, after.CpuSets);
            Assert.Equal(before.Throttling, after.Throttling);
            Assert.Equal(before.Priority, after.Priority);
        }
    }

    [Fact]
    public void Inverse_is_applied_and_undone_with_no_residue()
    {
        _control[Chrome.Id].Throttling = new PowerThrottlingState(0x4, 0x4); // timer-resolution bit owned by the app
        _control[Discord.Id].Priority = PriorityClass.AboveNormal;
        var before = State();

        var outcomes = Apply(PolicyKind.Inverse);

        Assert.NotEmpty(outcomes);
        Assert.All(outcomes, o => Assert.Equal(ActionStatus.Applied, o.Status));
        Assert.Equal(PriorityClass.BelowNormal, _control[Discord.Id].Priority);
        Assert.True(_control[Chrome.Id].Throttling.EcoQoS);
        Assert.Equal(0x4u, _control[Chrome.Id].Throttling.ControlMask & 0x4);
        Assert.Equal(outcomes.Count, _store.Current!.Entries.Count);

        var restored = Restorer.Restore(_control, JournalSession.Open(_store)!);

        Assert.All(restored, r => Assert.Equal(RestoreStatus.Restored, r.Status));
        AssertSameState(before, State());
        Assert.Null(_store.Current);
    }

    [Fact]
    public void Inverse_never_opens_the_game_nor_protected_processes()
    {
        Apply(PolicyKind.Inverse);

        Assert.Empty(_control.CallsOn(Cs2.Id));
        foreach (var pid in new[] { 0, 4, 600, 800, 1200, 1300, 1400, 1500, 1600, 1700, 1800 })
        {
            Assert.Empty(_control.CallsOn(pid));
        }
    }

    [Fact]
    public void Game_gets_only_its_CPU_Set()
    {
        var outcomes = Apply(PolicyKind.InverseAndGame);

        Assert.Equal(["Identify", "GetDefaultCpuSets", "SetDefaultCpuSets"], _control.CallsOn(Cs2.Id));
        Assert.Equal(16, _control[Cs2.Id].CpuSets.Count);
        Assert.Equal(PriorityClass.Normal, _control[Cs2.Id].Priority);
        Assert.Equal(default, _control[Cs2.Id].Throttling);
        Assert.Equal(Cs2, outcomes[0].Action.Process);
    }

    [Fact]
    public void Game_policy_touches_only_the_game()
    {
        var outcomes = Apply(PolicyKind.Game);

        var only = Assert.Single(outcomes);
        Assert.Equal(ActionStatus.Applied, only.Status);
        Assert.Equal([Cs2.Id], _control.Calls.Select(c => c.Pid).Distinct());
        var entry = Assert.IsType<CpuSetsEntry>(Assert.Single(_store.Current!.Entries));
        Assert.Equal(PlanSide.Game, entry.Side);
        Assert.Empty(entry.Previous);
        Assert.Equal(10_000 + Cs2.Id, entry.CreationTime);
    }

    [Fact]
    public void Every_change_is_in_the_journal_on_disk_before_it_is_made()
    {
        var checkedChanges = 0;
        _control.BeforeChange = (pid, call) =>
        {
            var last = Assert.IsAssignableFrom<ProcessJournalEntry>(_store.Current!.Entries[^1]);
            Assert.Equal(pid, last.ProcessId);
            checkedChanges++;
        };

        var outcomes = Apply(PolicyKind.InverseAndGame);

        Assert.Equal(outcomes.Count(o => o.Status == ActionStatus.Applied), checkedChanges);
    }

    [Fact]
    public void A_failed_change_leaves_no_journal_entry()
    {
        _control[Chrome.Id].FailChangesWith = 31;

        var outcomes = Apply(PolicyKind.Inverse);

        var chrome = outcomes.Where(o => o.Action.Process == Chrome).ToList();
        Assert.All(chrome, o => Assert.Equal(ActionStatus.Failed, o.Status));
        Assert.Equal(31, chrome[0].ErrorCode);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId == Chrome.Id);
    }

    [Fact]
    public void Access_denied_skips_the_process_and_records_nothing()
    {
        _control[Steam.Id].DenyOpen = true;
        _control[Discord.Id].DenyChanges = true;

        var outcomes = Apply(PolicyKind.Inverse);

        Assert.All(outcomes.Where(o => o.Action.Process == Steam), o => Assert.Equal(ActionStatus.AccessDenied, o.Status));
        Assert.All(outcomes.Where(o => o.Action.Process == Discord), o => Assert.Equal(ActionStatus.AccessDenied, o.Status));
        // After the CPU Set is denied the other changes are not even tried.
        Assert.Equal(["Identify", "GetDefaultCpuSets", "SetDefaultCpuSets"], _control.CallsOn(Discord.Id));
        Assert.DoesNotContain(_store.Current!.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId is 6000 or 6200);
    }

    [Fact]
    public void A_process_that_exited_is_reported_and_skipped()
    {
        _control[Steam.Id].Exited = true;

        var outcomes = Apply(PolicyKind.Inverse);

        Assert.All(outcomes.Where(o => o.Action.Process == Steam), o => Assert.Equal(ActionStatus.ProcessExited, o.Status));
    }

    [Fact]
    public void Priority_is_never_raised()
    {
        _control[Chrome.Id].Priority = PriorityClass.Idle;

        var outcomes = Apply(PolicyKind.Inverse);

        var priority = Assert.Single(outcomes, o => o.Action.Process == Chrome && o.Action is SetPriorityAction);
        Assert.Equal(ActionStatus.AlreadySet, priority.Status);
        Assert.Equal(PriorityClass.Idle, _control[Chrome.Id].Priority);
        Assert.DoesNotContain(_control.CallsOn(Chrome.Id), c => c == "SetPriorityClass");
    }

    [Fact]
    public void Values_already_in_place_are_not_recorded()
    {
        _control[Chrome.Id].Throttling = new PowerThrottlingState(1, 1);

        var outcomes = Apply(PolicyKind.Inverse);

        Assert.Equal(ActionStatus.AlreadySet, Assert.Single(outcomes, o => o.Action.Process == Chrome && o.Action is SetEcoQoSAction).Status);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<EcoQoSEntry>(), e => e.ProcessId == Chrome.Id);
    }

    [Fact]
    public void Applying_again_only_opens_new_processes()
    {
        Journal = JournalSession.Start(_store, "test", 42, _time);
        var applier = new Applier(_control, Journal, _time);
        var plan = Plan(Profile(PolicyKind.InverseAndGame));
        var first = applier.Apply(plan, Processes.Select(p => p.Id));
        var calls = _control.Calls.Count;

        var second = applier.Apply(plan, Processes.Select(p => p.Id));

        Assert.NotEmpty(first);
        Assert.Empty(second);
        Assert.Equal(calls, _control.Calls.Count);
    }

    [Fact]
    public void A_restarted_game_is_applied_again()
    {
        Journal = JournalSession.Start(_store, "test", 42, _time);
        var applier = new Applier(_control, Journal, _time);
        var profile = Profile(PolicyKind.Game);
        var plan = Plan(profile);
        applier.Apply(plan, Processes.Select(p => p.Id));

        // The game exits: the next pass forgets it. It comes back with the same PID but a new creation time.
        var withoutGame = Desktop(withGame: false);
        applier.Apply(Plan(profile, withoutGame), withoutGame.Select(p => p.Id));
        _control.Add(Cs2.Id, created: 99_999);
        var again = applier.Apply(plan, Processes.Select(p => p.Id));

        Assert.Equal(ActionStatus.Applied, Assert.Single(again).Status);
        Assert.Equal(2, _store.Current!.Entries.Count);
        Assert.Equal(99_999, Assert.IsType<CpuSetsEntry>(_store.Current.Entries[^1]).CreationTime);
    }
}
