using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Tests.Applying;
using ZSets.Core.Tests.Policies;
using ZSets.Core.Watching;
using static ZSets.Core.Tests.Policies.ChainFixtures;

namespace ZSets.Core.Tests.Watching;

public sealed class AutoApplyControllerTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private int? _heldSession;

    public AutoApplyControllerTests()
    {
        foreach (var p in ChainFixtures.Desktop())
        {
            _control.Add(p.Id, created: 10_000 + p.Id);
        }
    }

    private AutoApplyController Controller(params Profile[] profiles)
    {
        var controller = new AutoApplyController(PolicyFixtures.I7, _control, _store, TimeProvider.System, 4242, s => s == _heldSession);
        controller.SetProfiles(profiles);
        return controller;
    }

    private static Profile Game(string name = "cs2-test", string exe = "cs2.exe")
    {
        var profile = PolicyFixtures.Profile(PolicyKind.Game);
        profile.Name = name;
        profile.Executables = [exe];
        return profile;
    }

    [Fact]
    public void Nothing_happens_while_no_game_runs()
    {
        var controller = Controller(Game());

        var update = controller.Evaluate(ChainFixtures.Desktop(withGame: false));

        Assert.True(update.IsEmpty);
        Assert.Equal(WatchState.Idle, controller.State);
        Assert.Null(_store.Current);
        Assert.Empty(_control.Calls);
    }

    [Fact]
    public void Game_start_applies_and_game_exit_restores_everything()
    {
        var controller = Controller(Game());
        _control[Steam.Id].CpuSets = [0x110];

        var started = controller.Evaluate(ChainFixtures.Desktop());

        Assert.Equal("cs2-test", started.Started);
        Assert.Equal(WatchState.Active, controller.State);
        Assert.Equal([Cs2.Id], controller.GameProcesses.Select(p => p.Id));
        Assert.Equal(16, _control[Cs2.Id].CpuSets.Count);
        Assert.Equal(16, _control[Steam.Id].CpuSets.Count); // the chain (ADR-0014)
        Assert.NotNull(_store.Current);
        Assert.Equal(4242, _store.Current!.OwnerProcessId);

        _control[Cs2.Id].Exited = true;
        _control[Cs2Child.Id].Exited = true;
        var ended = controller.Evaluate(ChainFixtures.Desktop(withGame: false));

        Assert.Equal("cs2-test", ended.Ended);
        Assert.NotEmpty(ended.Restored);
        Assert.Equal(WatchState.Idle, controller.State);
        Assert.Equal([0x110u], _control[Steam.Id].CpuSets);
        Assert.Empty(_control[WebHelper.Id].CpuSets);
        Assert.Null(_store.Current); // journal deleted
    }

    [Fact]
    public void New_processes_are_picked_up_while_active()
    {
        var profile = PolicyFixtures.Profile(PolicyKind.InverseAndGame);
        var controller = Controller(profile);
        controller.Evaluate(ChainFixtures.Desktop());
        var before = _store.Current!.Entries.Count;

        var late = new ProcessInfo(8000, "notepad.exe", PolicyFixtures.Session, Explorer.Id, 5000);
        _control.Add(late.Id, created: 18_000);
        var update = controller.Evaluate([.. ChainFixtures.Desktop(), late]);

        Assert.Null(update.Started);
        Assert.Contains(update.Applied, o => o.Action.Process.Id == late.Id && o.Status == ActionStatus.Applied);
        Assert.True(_store.Current!.Entries.Count > before);
        Assert.NotEmpty(_control[late.Id].CpuSets);
    }

    [Fact]
    public void Repeated_passes_do_not_reopen_handled_processes()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());
        var calls = _control.Calls.Count;

        var update = controller.Evaluate(ChainFixtures.Desktop());

        Assert.True(update.IsEmpty);
        Assert.Equal(calls, _control.Calls.Count);
    }

    [Fact]
    public void First_enabled_profile_with_a_running_game_wins()
    {
        var other = Game("other-game", "other.exe");
        var controller = Controller(other, Game());

        var update = controller.Evaluate(ChainFixtures.Desktop());

        Assert.Equal("cs2-test", update.Started);
    }

    [Fact]
    public void Game_processes_in_session_0_do_not_start_a_session()
    {
        var controller = Controller(Game("svc", "gamesvc.exe"));
        var desktop = ChainFixtures.Desktop();
        desktop.Add(new ProcessInfo(3300, "gamesvc.exe", 0, Services.Id, 950));

        var update = controller.Evaluate(desktop);

        Assert.Null(update.Started);
        Assert.Equal(WatchState.Idle, controller.State);
    }

    [Fact]
    public void A_session_held_by_zsets_apply_is_left_alone_and_noted_once()
    {
        _heldSession = PolicyFixtures.Session;
        var controller = Controller(Game());

        var first = controller.Evaluate(ChainFixtures.Desktop());
        var second = controller.Evaluate(ChainFixtures.Desktop());

        Assert.Null(first.Started);
        Assert.Single(first.Notes);
        Assert.True(second.IsEmpty);
        Assert.Empty(_control.Calls);

        _heldSession = null;
        Assert.Equal("cs2-test", controller.Evaluate(ChainFixtures.Desktop()).Started);
    }

    [Fact]
    public void Pause_restores_and_ignores_games_until_resume()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());

        var paused = controller.Pause();

        Assert.Equal("cs2-test", paused.Ended);
        Assert.Equal(WatchState.Paused, controller.State);
        Assert.Empty(_control[Cs2.Id].CpuSets);
        Assert.True(controller.Evaluate(ChainFixtures.Desktop()).IsEmpty);

        controller.Resume();
        Assert.Equal("cs2-test", controller.Evaluate(ChainFixtures.Desktop()).Started);
    }

    [Fact]
    public void Disabling_the_active_profile_ends_its_session()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());

        var update = controller.SetProfiles([]);

        Assert.Equal("cs2-test", update.Ended);
        Assert.Empty(_control[Cs2.Id].CpuSets);
        Assert.Equal(WatchState.Idle, controller.State);
    }

    [Fact]
    public void Stop_restores_the_running_session()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());

        var update = controller.Stop("service stopping");

        Assert.Equal("cs2-test", update.Ended);
        Assert.Contains("service stopping", update.Notes);
        Assert.Null(_store.Current);
        Assert.True(controller.Stop("again").IsEmpty);
    }

    [Fact]
    public void Recover_undoes_a_journal_left_by_a_killed_service()
    {
        // First service instance applies and then "dies" without restoring.
        var dead = Controller(Game());
        dead.Evaluate(ChainFixtures.Desktop());
        Assert.NotEmpty(_control[Cs2.Id].CpuSets);

        var fresh = new AutoApplyController(PolicyFixtures.I7, _control, _store, TimeProvider.System, 4343);
        var recovered = fresh.Recover();

        Assert.NotNull(recovered);
        Assert.All(recovered!, r => Assert.Equal(RestoreStatus.Restored, r.Status));
        Assert.Empty(_control[Cs2.Id].CpuSets);
        Assert.Empty(_control[Steam.Id].CpuSets);
        Assert.Null(_store.Current);
        Assert.Null(fresh.Recover());
    }

    [Fact]
    public void Entries_that_cannot_be_undone_are_kept_for_the_next_session()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());
        _control[Steam.Id].DenyChanges = true;

        _control[Cs2.Id].Exited = true;
        _control[Cs2Child.Id].Exited = true;
        var ended = controller.Evaluate(ChainFixtures.Desktop(withGame: false));

        Assert.Contains(ended.Restored, r => r.Status == RestoreStatus.AccessDenied);
        Assert.NotNull(_store.Current); // kept on disk

        _control[Steam.Id].DenyChanges = false;
        var cs2Again = Cs2 with { Id = 7200, CreationTime = 9000 };
        _control.Add(cs2Again.Id, created: 19_000);
        var desktop = ChainFixtures.Desktop(withGame: false);
        desktop.Add(cs2Again);
        var update = controller.Evaluate(desktop);

        // The leftover was retried first (Steam restored), then the new session applied.
        Assert.Equal("cs2-test", update.Started);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<ProcessJournalEntry>(), e => e.ProcessId == Cs2.Id);
    }

    [Fact]
    public void A_profile_that_does_not_fit_the_cpu_is_refused()
    {
        var controller = new AutoApplyController(
            ZSets.Core.Topology.TopologyBuilder.Build(Fixtures.Uniform(8)), _control, _store, TimeProvider.System, 1);

        Assert.Throws<PolicyException>(() => controller.SetProfiles([Game()]));
        Assert.Empty(controller.Profiles);
    }

    [Fact]
    public void Duplicate_profiles_are_refused()
    {
        var controller = Controller();

        Assert.Throws<PolicyException>(() => controller.SetProfiles([Game(), Game()]));
    }

    [Fact]
    public void Restore_now_undoes_and_leaves_the_running_game_alone_until_it_starts_again()
    {
        var controller = Controller(Game());
        controller.Evaluate(ChainFixtures.Desktop());

        var restored = controller.RestoreNow();

        Assert.Equal("cs2-test", restored.Ended);
        Assert.Equal(WatchState.Idle, controller.State);
        Assert.Null(_store.Current);
        Assert.True(controller.Evaluate(ChainFixtures.Desktop()).IsEmpty);
        Assert.Equal(WatchState.Idle, controller.State);

        // The game exits and starts again with a new process ID: applied again, no sticky pause.
        controller.Evaluate(ChainFixtures.Desktop(withGame: false));
        var again = ChainFixtures.Desktop().Select(p => p.Id == Cs2.Id ? p with { Id = 9_999 } : p).ToList();
        _control.Add(9_999, created: 99_999);
        Assert.Equal("cs2-test", controller.Evaluate(again).Started);
    }

    [Fact]
    public void Restore_now_without_a_session_does_nothing()
    {
        Assert.True(Controller(Game()).RestoreNow().IsEmpty);
    }
}

public sealed class AutoApplyControllerPowerTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly ZSets.Core.Tests.Power.FakePowerControl _power = new();

    public AutoApplyControllerPowerTests()
    {
        foreach (var p in ChainFixtures.Desktop())
        {
            _control.Add(p.Id, created: 10_000 + p.Id);
        }
    }

    private AutoApplyController Controller(ZSets.Core.Power.IPowerControl? power)
    {
        var profile = PolicyFixtures.Profile(PolicyKind.Game);
        profile.Name = "cs2-power";
        profile.Executables = ["cs2.exe"];
        profile.Power = new PowerRules { Mode = PowerMode.Session, Settings = new Dictionary<string, uint> { ["CPMINCORES1"] = 100 } };
        var controller = new AutoApplyController(PolicyFixtures.I7, _control, _store, TimeProvider.System, 4242, power: power);
        controller.SetProfiles([profile]);
        return controller;
    }

    [Fact]
    public void Session_power_plan_follows_the_game()
    {
        var controller = Controller(_power);

        var started = controller.Evaluate(ChainFixtures.Desktop());
        Assert.Contains(started.Notes, n => n.Contains("zSets session (cs2-power) active", StringComparison.Ordinal));
        Assert.NotEqual(ZSets.Core.Tests.Power.FakePowerControl.UserPlan, _power.Active);
        Assert.Contains(_store.Current!.Entries, e => e is PowerPlanEntry);

        var held = controller.Evaluate(ChainFixtures.Desktop());
        Assert.DoesNotContain(held.Notes, n => n.Contains("power plan", StringComparison.Ordinal));

        var ended = controller.Evaluate(ChainFixtures.Desktop(withGame: false));
        Assert.Equal("cs2-power", ended.Ended);
        Assert.Equal(ZSets.Core.Tests.Power.FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void Stop_restores_the_power_plan()
    {
        var controller = Controller(_power);
        controller.Evaluate(ChainFixtures.Desktop());

        controller.Stop("service stopping");

        Assert.Equal(ZSets.Core.Tests.Power.FakePowerControl.UserPlan, _power.Active);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void Recover_undoes_a_leftover_power_plan()
    {
        var crashed = Controller(_power);
        crashed.Evaluate(ChainFixtures.Desktop());

        var outcomes = Controller(_power).Recover();

        Assert.NotNull(outcomes);
        Assert.Equal(ZSets.Core.Tests.Power.FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
    }

    [Fact]
    public void Without_power_calls_the_plan_is_left_alone()
    {
        var controller = Controller(power: null);

        controller.Evaluate(ChainFixtures.Desktop());

        Assert.Equal(ZSets.Core.Tests.Power.FakePowerControl.UserPlan, _power.Active);
        Assert.DoesNotContain(_store.Current!.Entries, e => e is PowerPlanEntry);
    }

}
