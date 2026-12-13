using ZSets.Core.Applying;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

public sealed class PowerCoordinatorTests
{
    private static readonly PowerSettingId Hetero = PowerSettings.Known.Single(k => k.Alias == "HETEROPOLICY").Id;
    private static readonly PowerSettingId Epp1 = PowerSettings.Known.Single(k => k.Alias == "PERFEPP1").Id;
    private static readonly PowerSettingId Idle = PowerSettings.Known.Single(k => k.Alias == "IDLEDISABLE").Id;

    private readonly FakePowerControl _power = new();
    private readonly MemoryJournalStore _store = new();

    public PowerCoordinatorTests()
    {
        _power.Plans[FakePowerControl.UserPlan].Values[(Hetero, PowerSource.AC)] = 0;
        _power.Plans[FakePowerControl.UserPlan].Values[(Epp1, PowerSource.AC)] = 33;
    }

    private PowerCoordinator Coordinator() => new(_power, _store, TimeProvider.System, 42);

    private static PowerRequest Request(string owner, Dictionary<string, uint> settings, Dictionary<string, uint>? experimental = null) =>
        new(owner, new PowerPlan { Name = "p", Settings = settings, Experimental = experimental ?? [] });

    private FakePowerControl.Plan Session(PowerCoordinator c) => _power.Plans[c.Current!.SessionScheme];

    [Fact]
    public void First_request_activates_one_copy_with_its_settings()
    {
        var c = Coordinator();
        var lines = c.Update([Request("game cs2-game-power", new() { ["HETEROPOLICY"] = 4 })]);

        Assert.Contains("active", Assert.Single(lines), StringComparison.Ordinal);
        Assert.Equal(c.Current!.SessionScheme, _power.Active);
        Assert.Equal("zSets session (game cs2-game-power)", Session(c).Name);
        Assert.Equal(4u, Session(c).Values[(Hetero, PowerSource.AC)]);
        Assert.Equal(4u, Session(c).Values[(Hetero, PowerSource.DC)]);
        Assert.IsType<PowerPlanEntry>(Assert.Single(_store.Current!.Entries));
        Assert.Empty(c.Update([Request("game cs2-game-power", new() { ["HETEROPOLICY"] = 4 })]));
    }

    [Fact]
    public void Two_owners_share_one_copy_and_the_rule_wins_a_conflict()
    {
        var c = Coordinator();
        c.Update([Request("game cs2", new() { ["HETEROPOLICY"] = 4, ["PERFEPP1"] = 0 })]);
        var copy = c.Current!.SessionScheme;

        var lines = c.Update([Request("app handbrake", new() { ["PERFEPP1"] = 50 }), Request("game cs2", new() { ["HETEROPOLICY"] = 4, ["PERFEPP1"] = 0 })]);

        Assert.Equal(copy, c.Current!.SessionScheme);
        Assert.Equal(3, _power.Plans.Count);
        Assert.Equal(50u, Session(c).Values[(Epp1, PowerSource.AC)]);
        Assert.Equal(4u, Session(c).Values[(Hetero, PowerSource.AC)]);
        Assert.Contains(lines, l => l.Contains("PERFEPP1: app handbrake wants 50, game cs2 wants 0; 50 wins", StringComparison.Ordinal));
        Assert.Single(c.Applied.Conflicts);
    }

    [Fact]
    public void A_setting_no_one_wants_any_more_gets_the_users_value_back()
    {
        var c = Coordinator();
        c.Update([Request("app a", new() { ["PERFEPP1"] = 0 }), Request("game g", new() { ["HETEROPOLICY"] = 4 })]);
        c.Update([Request("game g", new() { ["HETEROPOLICY"] = 4 })]);

        Assert.Equal(33u, Session(c).Values[(Epp1, PowerSource.AC)]);
        Assert.Equal(4u, Session(c).Values[(Hetero, PowerSource.AC)]);
        Assert.Equal(c.Current!.SessionScheme, _power.Active);
    }

    [Fact]
    public void Last_owner_gone_brings_the_users_plan_back_and_deletes_the_copy()
    {
        var c = Coordinator();
        c.Update([Request("game g", new() { ["HETEROPOLICY"] = 4 }, new() { ["IDLEDISABLE"] = 1 })]);
        Assert.Equal(1u, Session(c).Values[(Idle, PowerSource.AC)]);

        var lines = c.Update([]);

        Assert.Contains("back to My plan", Assert.Single(lines), StringComparison.Ordinal);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Null(_store.Current);
        Assert.DoesNotContain(FakePowerControl.UserPlan, _power.Written);
    }

    [Fact]
    public void A_plan_the_user_switched_to_is_kept()
    {
        var c = Coordinator();
        c.Update([Request("game g", new() { ["HETEROPOLICY"] = 4 })]);
        _power.Active = PowerSettings.BalancedScheme;

        c.Update([Request("game g", new() { ["HETEROPOLICY"] = 3 })]);
        Assert.Equal(PowerSettings.BalancedScheme, _power.Active);

        Assert.Contains("the plan you switched to stays", Assert.Single(c.Stop("paused")), StringComparison.Ordinal);
        Assert.Equal(PowerSettings.BalancedScheme, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
    }

    [Fact]
    public void A_failure_is_undone_and_not_retried_until_the_requests_change()
    {
        var c = Coordinator();
        _power.FailActivate = ControlStatus.AccessDenied;

        Assert.Contains("not changed", Assert.Single(c.Update([Request("game g", new() { ["HETEROPOLICY"] = 4 })])), StringComparison.Ordinal);
        Assert.Null(c.Current);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Null(_store.Current);
        Assert.Empty(c.Update([Request("game g", new() { ["HETEROPOLICY"] = 4 })]));

        _power.FailActivate = ControlStatus.Ok;
        c.Update([Request("game g", new() { ["HETEROPOLICY"] = 3 })]);
        Assert.NotNull(c.Current);
    }

    [Fact]
    public void A_missing_setting_refuses_the_plan()
    {
        var c = Coordinator();
        var lines = c.Update([Request("app a", new() { ["2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226"] = 0 })]);

        Assert.Contains("does not exist on this machine", Assert.Single(lines), StringComparison.Ordinal);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
    }

    [Fact]
    public void Recover_undoes_a_copy_left_by_a_crash()
    {
        Coordinator().Update([Request("game g", new() { ["HETEROPOLICY"] = 4 })]);

        var fresh = Coordinator();
        var lines = fresh.Recover();

        Assert.Contains("earlier run", Assert.Single(lines), StringComparison.Ordinal);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.Equal(2, _power.Plans.Count);
        Assert.Null(_store.Current);
        Assert.Null(fresh.Current);
    }
}
