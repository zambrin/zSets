using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.ProcessSets;
using ZSets.Core.Tests.Applying;
using ZSets.Core.Tests.Policies;
using ZSets.Core.Watching;
using static ZSets.Core.Tests.Policies.ChainFixtures;
using static ZSets.Core.Tests.ProcessSets.ProcessSetPlannerTests;

namespace ZSets.Core.Tests.ProcessSets;

public sealed class ProcessSetControllerTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly MemoryJournalStore _gameStore = new();

    public ProcessSetControllerTests()
    {
        foreach (var p in ProcessSetPlannerTests.Desktop())
        {
            _control.Add(p.Id, created: 10_000 + p.Id);
        }
    }

    private ProcessSetController Controller(params ProcessSetRule[] rules)
    {
        var controller = new ProcessSetController(PolicyFixtures.I7, _control, _store, TimeProvider.System, 4242);
        controller.SetRules(rules);
        return controller;
    }

    private static ProcessSetRule Obs(ProcessSetCores? cores = null) => new() { App = "obs64", Cores = cores ?? ProcessSetCores.Efficiency };

    private static WatchUpdate Pass(ProcessSetController controller, List<ProcessInfo>? processes = null, IReadOnlyList<string>? games = null)
    {
        processes ??= ProcessSetPlannerTests.Desktop();
        return controller.Apply(controller.Plan(processes, games ?? []), processes);
    }

    [Fact]
    public void Applies_to_the_app_and_its_children_and_journals_each_change()
    {
        var controller = Controller(Obs());

        var update = Pass(controller);

        Assert.Equal(3, update.Applied.Count(o => o.Status == ActionStatus.Applied));
        Assert.Equal(12, _control[ProcessSetPlannerTests.Obs.Id].CpuSets.Count);
        Assert.Equal(12, _control[ObsGrandchild.Id].CpuSets.Count);
        Assert.Equal(3, controller.JournalEntries);
        Assert.Equal(ProcessSetController.JournalName, _store.Current!.Profile);
        Assert.All(_store.Current.Entries.OfType<CpuSetsEntry>(), e => Assert.Equal(PlanSide.ProcessSet, e.Side));
    }

    [Fact]
    public void Second_pass_opens_nothing_new()
    {
        var controller = Controller(Obs());
        Pass(controller);
        var calls = _control.Calls.Count;

        var update = Pass(controller);

        Assert.Empty(update.Applied);
        Assert.Equal(calls, _control.Calls.Count);
    }

    [Fact]
    public void Removing_the_rule_restores_at_once_and_deletes_the_journal()
    {
        _control[ProcessSetPlannerTests.Obs.Id].CpuSets = [0x110];
        var controller = Controller(Obs());
        Pass(controller);

        var update = controller.SetRules([]);

        Assert.Equal(3, update.Restored.Count);
        Assert.Equal([0x110u], _control[ProcessSetPlannerTests.Obs.Id].CpuSets);
        Assert.Empty(_control[ObsBrowser.Id].CpuSets);
        Assert.Null(_store.Current);
        Assert.True(Pass(controller).IsEmpty);
    }

    [Fact]
    public void Changing_the_cores_of_a_rule_moves_the_processes()
    {
        var controller = Controller(Obs());
        Pass(controller);

        controller.SetRules([Obs(ProcessSetCores.Performance)]);
        Pass(controller);

        Assert.Equal(16, _control[ProcessSetPlannerTests.Obs.Id].CpuSets.Count);
        Assert.Equal(3, controller.JournalEntries);
    }

    [Fact]
    public void A_child_that_exits_leaves_the_journal()
    {
        var controller = Controller(Obs());
        Pass(controller);
        _control[ObsGrandchild.Id].Exited = true;

        Pass(controller, [.. ProcessSetPlannerTests.Desktop().Where(p => p.Id != ObsGrandchild.Id)]);

        Assert.Equal(2, controller.JournalEntries);
    }

    [Fact]
    public void Pause_restores_and_resume_applies_again()
    {
        var controller = Controller(Obs());
        Pass(controller);

        var paused = controller.Pause();
        Assert.Equal(3, paused.Restored.Count);
        Assert.Empty(_control[ProcessSetPlannerTests.Obs.Id].CpuSets);
        Assert.True(Pass(controller).IsEmpty);

        controller.Resume();
        Pass(controller);
        Assert.Equal(12, _control[ProcessSetPlannerTests.Obs.Id].CpuSets.Count);
    }

    [Fact]
    public void Recover_undoes_a_journal_left_by_a_killed_service()
    {
        Pass(Controller(Obs()));

        var fresh = new ProcessSetController(PolicyFixtures.I7, _control, _store, TimeProvider.System, 4243);
        var outcomes = fresh.Recover();

        Assert.Equal(3, outcomes!.Count);
        Assert.Empty(_control[ProcessSetPlannerTests.Obs.Id].CpuSets);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void Duplicate_rules_are_refused()
    {
        var controller = Controller();

        Assert.Throws<PolicyException>(() => controller.SetRules([Obs(), new ProcessSetRule { App = "OBS64.exe" }]));
    }

    [Theory]
    [InlineData(PolicyKind.Game)]
    [InlineData(PolicyKind.InverseAndGame)]
    public void The_rule_wins_over_a_game_session(PolicyKind policy)
    {
        // OBS on the P-cores while CS2 runs: the profile sends the background to the E-cores, OBS stays put.
        var sets = Controller(Obs(ProcessSetCores.Performance));
        var game = new AutoApplyController(PolicyFixtures.I7, _control, _gameStore, TimeProvider.System, 4242);
        var profile = PolicyFixtures.Profile(policy);
        game.SetProfiles([profile]);
        var processes = ProcessSetPlannerTests.Desktop();

        var plan = sets.Plan(processes, game.GameExecutables);
        game.Evaluate(processes, plan.Owned);
        sets.Apply(plan, processes);

        Assert.Equal(WatchState.Active, game.State);
        Assert.Equal(16, _control[ProcessSetPlannerTests.Obs.Id].CpuSets.Count);
        Assert.Equal(16, _control[ObsBrowser.Id].CpuSets.Count);
        Assert.DoesNotContain(_gameStore.Current!.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId is 8000 or 8010 or 8020);
        if (policy == PolicyKind.InverseAndGame)
        {
            Assert.Equal(PolicyKind.InverseAndGame, profile.Policy);
            Assert.NotEmpty(_control[Discord.Id].CpuSets); // other background apps still move
        }

        // Game exits: the game session restores its own changes and leaves the rule's.
        _control[Cs2.Id].Exited = true;
        _control[Cs2Child.Id].Exited = true;
        var after = ProcessSetPlannerTests.Desktop(withGame: false);
        plan = sets.Plan(after, game.GameExecutables);
        game.Evaluate(after, plan.Owned);
        sets.Apply(plan, after);

        Assert.Equal(WatchState.Idle, game.State);
        Assert.Equal(16, _control[ProcessSetPlannerTests.Obs.Id].CpuSets.Count);
        Assert.Empty(_control[Discord.Id].CpuSets);
    }

    [Fact]
    public void A_process_the_game_had_moved_is_handed_to_a_new_rule()
    {
        var game = new AutoApplyController(PolicyFixtures.I7, _control, _gameStore, TimeProvider.System, 4242);
        game.SetProfiles([PolicyFixtures.Profile(PolicyKind.InverseAndGame)]);
        var sets = Controller();
        var processes = ProcessSetPlannerTests.Desktop();
        game.Evaluate(processes, sets.Plan(processes, game.GameExecutables).Owned);
        var background = _control[Discord.Id].CpuSets.ToList();
        Assert.NotEmpty(background);

        sets.SetRules([new ProcessSetRule { App = "Discord", Cores = ProcessSetCores.Performance }]);
        var plan = sets.Plan(processes, game.GameExecutables);
        game.Evaluate(processes, plan.Owned);
        sets.Apply(plan, processes);

        Assert.Equal(16, _control[Discord.Id].CpuSets.Count);
        Assert.DoesNotContain(_gameStore.Current!.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId == Discord.Id);
    }
}
