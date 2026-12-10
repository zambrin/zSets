using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

public sealed class PowerSessionTests
{
    private static readonly PowerSettingId PCoresMin = PowerSettings.Known.Single(k => k.Alias == "CPMINCORES1").Id;

    private readonly FakePowerControl _power = new();
    private readonly MemoryJournalStore _store = new();
    private readonly JournalSession _journal;

    public PowerSessionTests() => _journal = JournalSession.Start(_store, "test", 42, TimeProvider.System);

    private static Profile Profile(PowerMode mode = PowerMode.Session, Dictionary<string, uint>? settings = null) => new()
    {
        Name = "cs2-test",
        Executables = ["cs2.exe"],
        Power = new PowerRules { Mode = mode, Settings = settings ?? new Dictionary<string, uint> { ["CPMINCORES1"] = 100 } },
    };

    private PowerSession Session(Profile? profile = null) => new(_power, _journal, profile ?? Profile(), TimeProvider.System);

    [Fact]
    public void Coexist_never_touches_the_power_plan()
    {
        var session = Session(Profile(PowerMode.Coexist, []));

        Assert.Equal(PowerChange.None, session.Update(gameRunning: true).Change);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Empty(_journal.Entries);
    }

    [Fact]
    public void Game_start_activates_a_copy_with_the_profile_settings()
    {
        var outcome = Session().Update(gameRunning: true);

        Assert.Equal(PowerChange.Activated, outcome.Change);
        var entry = Assert.IsType<PowerPlanEntry>(Assert.Single(_store.Current!.Entries));
        Assert.Equal(FakePowerControl.UserPlan, entry.PreviousScheme);
        Assert.Equal("My plan", entry.PreviousSchemeName);
        Assert.Equal(entry.SessionScheme, _power.Active);
        var plan = _power.Plans[entry.SessionScheme];
        Assert.Equal("zSets session (cs2-test)", plan.Name);
        Assert.Equal(100u, plan.Values[(PCoresMin, PowerSource.AC)]);
        Assert.Equal(100u, plan.Values[(PCoresMin, PowerSource.DC)]);
    }

    [Fact]
    public void User_plans_are_never_written()
    {
        var session = Session();
        session.Update(gameRunning: true);
        session.Update(gameRunning: false);

        Assert.DoesNotContain(FakePowerControl.UserPlan, _power.Written);
        Assert.DoesNotContain(PowerSettings.BalancedScheme, _power.Written);
    }

    [Fact]
    public void Game_exit_reactivates_the_previous_plan_and_deletes_the_copy()
    {
        var session = Session();
        session.Update(gameRunning: true);
        var created = session.Current!.SessionScheme;

        var outcome = session.Update(gameRunning: false);

        Assert.Equal(PowerChange.Deactivated, outcome.Change);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.False(_power.Plans.ContainsKey(created));
        Assert.Empty(_journal.Entries);
    }

    [Fact]
    public void Holding_with_the_game_running_does_nothing_more()
    {
        var session = Session();
        session.Update(gameRunning: true);

        Assert.Equal(PowerChange.None, session.Update(gameRunning: true).Change);
        Assert.Equal(3, _power.Plans.Count);
    }

    [Fact]
    public void Entry_is_written_before_the_plan_is_created()
    {
        _power.FailDuplicate = ControlStatus.AccessDenied;
        var saves = _store.SaveCount;

        var outcome = Session().Update(gameRunning: true);

        Assert.Equal(PowerChange.ActivateFailed, outcome.Change);
        Assert.Contains("access denied", outcome.Message, StringComparison.Ordinal);
        Assert.True(_store.SaveCount > saves, "the entry must be saved before the copy is attempted");
        Assert.Empty(_journal.Entries);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
    }

    [Fact]
    public void Failed_activation_is_cleaned_up_and_not_retried_until_the_game_exits()
    {
        _power.FailActivate = ControlStatus.AccessDenied;
        var session = Session();

        Assert.Equal(PowerChange.ActivateFailed, session.Update(gameRunning: true).Change);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Empty(_journal.Entries);
        Assert.Equal(PowerChange.None, session.Update(gameRunning: true).Change);

        _power.FailActivate = ControlStatus.Ok;
        session.Update(gameRunning: false);
        Assert.Equal(PowerChange.Activated, session.Update(gameRunning: true).Change);
    }

    [Fact]
    public void Setting_missing_on_this_machine_fails_without_writing_it()
    {
        _power.Existing.Remove(PCoresMin);

        var outcome = Session().Update(gameRunning: true);

        Assert.Equal(PowerChange.ActivateFailed, outcome.Change);
        Assert.Contains("CPMINCORES1 does not exist", outcome.Message, StringComparison.Ordinal);
        Assert.Equal(2, _power.Plans.Count);
    }

    [Fact]
    public void Failed_deactivation_keeps_the_entry_for_restore()
    {
        var session = Session();
        session.Update(gameRunning: true);
        _power.FailDelete = ControlStatus.AccessDenied;

        var outcome = session.Update(gameRunning: false);

        Assert.Equal(PowerChange.DeactivateFailed, outcome.Change);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.Single(_journal.Entries);
    }
}

public sealed class PowerRestoreTests
{
    private readonly FakePowerControl _power = new();

    private static PowerPlanEntry Entry(Guid session, Guid? previous = null) => new()
    {
        PreviousScheme = previous ?? FakePowerControl.UserPlan,
        PreviousSchemeName = "My plan",
        SessionScheme = session,
        SessionSchemeName = "zSets session (t)",
    };

    private Guid AddSessionPlan(bool active)
    {
        var id = Guid.NewGuid();
        _power.Plans[id] = new FakePowerControl.Plan("zSets session (t)");
        if (active)
        {
            _power.Active = id;
        }

        return id;
    }

    [Fact]
    public void Crash_before_the_copy_counts_as_restored()
    {
        var outcome = PowerRestore.Undo(_power, Entry(Guid.NewGuid()));

        Assert.Equal(RestoreStatus.Restored, outcome.Status);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
    }

    [Fact]
    public void Crash_after_the_copy_deletes_the_inactive_copy()
    {
        var id = AddSessionPlan(active: false);

        Assert.Equal(RestoreStatus.Restored, PowerRestore.Undo(_power, Entry(id)).Status);
        Assert.False(_power.Plans.ContainsKey(id));
    }

    [Fact]
    public void Reboot_with_the_copy_active_brings_the_previous_plan_back()
    {
        var id = AddSessionPlan(active: true);

        Assert.Equal(RestoreStatus.Restored, PowerRestore.Undo(_power, Entry(id)).Status);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.False(_power.Plans.ContainsKey(id));
    }

    [Fact]
    public void Previous_plan_deleted_meanwhile_falls_back_to_Balanced()
    {
        var id = AddSessionPlan(active: true);
        _power.Plans.Remove(FakePowerControl.UserPlan);

        Assert.True(PowerRestore.Undo(_power, Entry(id)).Settled);
        Assert.Equal(PowerSettings.BalancedScheme, _power.Active);
    }

    [Fact]
    public void User_switched_plan_is_kept_and_the_copy_deleted()
    {
        var id = AddSessionPlan(active: false);
        _power.Active = PowerSettings.BalancedScheme;

        var outcome = PowerRestore.Undo(_power, Entry(id));

        Assert.Equal(RestoreStatus.ChangedByOthers, outcome.Status);
        Assert.Equal(PowerSettings.BalancedScheme, _power.Active);
        Assert.False(_power.Plans.ContainsKey(id));
    }

    [Fact]
    public void Restorer_replays_power_entries_with_process_entries()
    {
        var store = new MemoryJournalStore();
        var journal = JournalSession.Start(store, "t", 1, TimeProvider.System);
        var id = AddSessionPlan(active: true);
        journal.Add(Entry(id));

        var outcomes = Restorer.Restore(new Applying.FakeProcessControl(), JournalSession.Open(store)!, _power);

        Assert.Equal(RestoreStatus.Restored, Assert.Single(outcomes).Status);
        Assert.Null(store.Current);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
    }

    [Fact]
    public void Restorer_without_power_calls_keeps_power_entries()
    {
        var store = new MemoryJournalStore();
        var journal = JournalSession.Start(store, "t", 1, TimeProvider.System);
        journal.Add(Entry(AddSessionPlan(active: true)));

        var outcomes = Restorer.Restore(new Applying.FakeProcessControl(), JournalSession.Open(store)!);

        Assert.Equal(RestoreStatus.Failed, Assert.Single(outcomes).Status);
        Assert.Single(store.Current!.Entries);
    }

    [Fact]
    public void Power_entry_survives_the_journal_file_format()
    {
        var entry = Entry(Guid.NewGuid());
        var journal = new Journal { Profile = "t", Entries = [entry] };

        var json = JournalJson.Serialize(journal);
        var back = Assert.IsType<PowerPlanEntry>(Assert.Single(JournalJson.Deserialize(json).Entries));

        Assert.Contains("\"kind\": \"powerPlan\"", json, StringComparison.Ordinal);
        Assert.Equal(entry.SessionScheme, back.SessionScheme);
        Assert.Equal(entry.PreviousScheme, back.PreviousScheme);
    }
}
