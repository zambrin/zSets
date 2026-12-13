using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

public sealed class PowerPlanInstallerTests
{
    private static readonly PowerSettingId Hetero = PowerSettings.Known.Single(k => k.Alias == "HETEROPOLICY").Id;
    private static readonly PowerSettingId Idle = PowerSettings.Known.Single(k => k.Alias == "IDLEDISABLE").Id;
    private static readonly PowerSettingId Epp = PowerSettings.Known.Single(k => k.Alias == "PERFEPP1").Id;
    private static readonly PowerSettingId UsbSuspend = new(new("2a737441-1930-4402-8d77-b2bebba308a3"), new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"));
    private static readonly PowerSettingId Unknown = new(Guid.NewGuid(), Guid.NewGuid());

    private readonly FakePowerControl _power = new();
    private readonly PowerPlanInstaller _installer;

    public PowerPlanInstallerTests()
    {
        _power.Existing.Add(UsbSuspend);
        _power.Plans[PowerSettings.BalancedScheme].Values[(UsbSuspend, PowerSource.AC)] = 1;
        _power.Plans[PowerSettings.BalancedScheme].Values[(UsbSuspend, PowerSource.DC)] = 1;
        _installer = new PowerPlanInstaller(_power, () => DateTime.UnixEpoch);
    }

    private static PowerPlan Boost(uint hetero = 4) => new()
    {
        Name = "boost",
        Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = hetero, [UsbSuspend.ToString()] = 0 },
    };

    [Fact]
    public void Install_copies_Balanced_names_it_writes_AC_and_DC_and_never_activates()
    {
        var outcome = _installer.Install(Boost(), existing: null);

        var plan = _power.Plans[outcome.Plan.Scheme];
        Assert.Equal("zSets · boost", plan.Name);
        Assert.Equal(4u, plan.Values[(Hetero, PowerSource.AC)]);
        Assert.Equal(4u, plan.Values[(Hetero, PowerSource.DC)]);
        Assert.Equal(0u, plan.Values[(UsbSuspend, PowerSource.DC)]);
        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
        Assert.DoesNotContain(FakePowerControl.UserPlan, _power.Written);
        Assert.DoesNotContain(PowerSettings.BalancedScheme, _power.Written);
        Assert.False(outcome.Updated);
        Assert.Equal(2, outcome.Plan.Written.Count);
        Assert.Equal(InstalledPlanState.Ok, _installer.Check(outcome.Plan));
    }

    [Fact]
    public void Install_skips_settings_this_PC_does_not_have()
    {
        var plan = Boost() with { Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = 4, [Unknown.ToString()] = 1 } };

        var outcome = _installer.Install(plan, existing: null);

        Assert.Equal([Unknown.ToString()], outcome.Skipped);
        Assert.Single(outcome.Plan.Written);
    }

    [Fact]
    public void Reinstall_rewrites_in_place_and_puts_dropped_settings_back_to_Balanced()
    {
        var first = _installer.Install(Boost(), existing: null).Plan;
        var smaller = new PowerPlan { Name = "boost", Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = 3 } };

        var second = _installer.Install(smaller, first);

        Assert.True(second.Updated);
        Assert.Equal(first.Scheme, second.Plan.Scheme);
        Assert.Equal(3u, _power.Plans[first.Scheme].Values[(Hetero, PowerSource.AC)]);
        Assert.Equal(1u, _power.Plans[first.Scheme].Values[(UsbSuspend, PowerSource.AC)]);
        Assert.Single(second.Plan.Written);
    }

    [Fact]
    public void A_plan_changed_outside_zSets_is_reported_and_kept_unless_forced()
    {
        var first = _installer.Install(Boost(), existing: null).Plan;
        _power.Plans[first.Scheme].Values[(Hetero, PowerSource.DC)] = 2;

        Assert.Equal(InstalledPlanState.ChangedOutside, _installer.Check(first));
        var refused = Assert.Throws<PolicyException>(() => _installer.Install(Boost(), first));
        Assert.Contains("changed outside zSets", refused.Message, StringComparison.Ordinal);
        Assert.Equal(2u, _power.Plans[first.Scheme].Values[(Hetero, PowerSource.DC)]);

        _installer.Install(Boost(), first, force: true);
        Assert.Equal(4u, _power.Plans[first.Scheme].Values[(Hetero, PowerSource.DC)]);
    }

    [Fact]
    public void A_plan_deleted_in_Windows_is_Gone_and_installs_again_fresh()
    {
        var first = _installer.Install(Boost(), existing: null).Plan;
        _power.Plans.Remove(first.Scheme);

        Assert.Equal(InstalledPlanState.Gone, _installer.Check(first));
        var again = _installer.Install(Boost(), first);

        Assert.False(again.Updated);
        Assert.NotEqual(first.Scheme, again.Plan.Scheme);
    }

    [Fact]
    public void A_failed_install_leaves_no_plan_behind()
    {
        _power.FailDuplicate = ControlStatus.AccessDenied;
        var before = _power.Plans.Count;

        Assert.Throws<PolicyException>(() => _installer.Install(Boost(), existing: null));
        Assert.Equal(before, _power.Plans.Count);
    }

    [Fact]
    public void Uninstall_switches_to_Balanced_when_the_plan_is_active()
    {
        var plan = _installer.Install(Boost(), existing: null).Plan;
        _power.Active = plan.Scheme;

        var line = _installer.Uninstall(plan);

        Assert.Contains("Balanced is active now", line, StringComparison.Ordinal);
        Assert.Equal(PowerSettings.BalancedScheme, _power.Active);
        Assert.False(_power.Plans.ContainsKey(plan.Scheme));
        Assert.Contains("already gone", _installer.Uninstall(plan), StringComparison.Ordinal);
    }

    [Fact]
    public void Uninstall_leaves_the_active_plan_alone_when_it_is_another()
    {
        var plan = _installer.Install(Boost(), existing: null).Plan;

        _installer.Uninstall(plan);

        Assert.Equal(FakePowerControl.UserPlan, _power.Active);
    }

    [Fact]
    public void Install_whole_imports_the_file_under_the_imported_name()
    {
        var file = new FakePowerControl.Plan("Guide ultimate");
        file.Values[(Hetero, PowerSource.AC)] = 2;
        _power.Files["guide.pow"] = file;

        var plan = _installer.InstallWhole("guide.pow", "guide");

        Assert.True(plan.Imported);
        Assert.Equal("zSets · imported guide", _power.Plans[plan.Scheme].Name);
        Assert.Equal(InstalledPlanState.Ok, _installer.Check(plan));
        Assert.Throws<PolicyException>(() => _installer.InstallWhole("missing.pow", "x"));
        Assert.Throws<PolicyException>(() => _installer.Install(Boost() with { Name = "guide" }, plan));
    }

    [Fact]
    public void Reading_a_pow_file_reports_known_settings_counts_others_and_deletes_it()
    {
        _power.Existing.Add(Unknown);
        var file = new FakePowerControl.Plan("Guide ultimate");
        foreach (var source in new[] { PowerSource.AC, PowerSource.DC })
        {
            file.Values[(Hetero, source)] = 4;
            file.Values[(Idle, source)] = 1;
            file.Values[(UsbSuspend, source)] = 1;
            file.Values[(Unknown, source)] = 9;
        }

        file.Values[(Epp, PowerSource.DC)] = 50;
        _power.Files["guide.pow"] = file;
        var before = _power.Plans.Count;

        var report = PowFileReader.Read(_power, "guide.pow");

        Assert.Equal(before, _power.Plans.Count);
        Assert.Equal("Guide ultimate", report.FileName);
        Assert.Equal(1, report.OtherChanged);
        var hetero = Assert.Single(report.Known, k => k.Key == "HETEROPOLICY");
        Assert.True(hetero.Differs);
        Assert.Equal(0u, hetero.BalancedAC);
        Assert.False(Assert.Single(report.Known, k => k.Key == UsbSuspend.ToString()).Differs);
        Assert.Contains("USB selective suspend", Assert.Single(report.Known, k => k.Key == UsbSuspend.ToString()).Description, StringComparison.Ordinal);

        var plan = report.Suggested!;
        Assert.Equal("Guide-ultimate", plan.Name);
        Assert.Equal(4u, plan.Settings["HETEROPOLICY"]);
        Assert.Equal(1u, plan.Experimental["IDLEDISABLE"]);
        Assert.False(plan.Settings.ContainsKey("PERFEPP1"));
        PowerPlan.Validate(plan);
    }

    [Fact]
    public void A_file_Windows_refuses_is_an_error_and_one_like_Balanced_suggests_nothing()
    {
        Assert.Throws<PolicyException>(() => PowFileReader.Read(_power, "nope.pow"));

        _power.Files["same.pow"] = _power.Plans[PowerSettings.BalancedScheme].Copy();
        var report = PowFileReader.Read(_power, "same.pow", "mine");

        Assert.Null(report.Suggested);
        Assert.Equal(0, report.OtherChanged);
    }

    [Theory]
    [InlineData("Ultimate Performance (tweaked)", "Ultimate-Performance-tweaked")]
    [InlineData("  ", "imported")]
    [InlineData("ok_name-1", "ok_name-1")]
    public void Plan_names_are_made_valid(string text, string expected)
    {
        Assert.Equal(expected, PowFileReader.PlanName(text));
        Assert.True(PowerPlan.IsValidName(PowFileReader.PlanName(text)));
    }
}
