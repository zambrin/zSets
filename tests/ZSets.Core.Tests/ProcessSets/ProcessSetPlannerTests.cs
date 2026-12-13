using ZSets.Core.Policies;
using ZSets.Core.ProcessSets;
using ZSets.Core.Tests.Policies;
using static ZSets.Core.Tests.Policies.ChainFixtures;

namespace ZSets.Core.Tests.ProcessSets;

public sealed class ProcessSetPlannerTests
{
    public static readonly ProcessInfo Obs = new(8000, "obs64.exe", PolicyFixtures.Session, Explorer.Id, 3000);
    public static readonly ProcessInfo ObsBrowser = new(8010, "obs-browser-page.exe", PolicyFixtures.Session, Obs.Id, 3100);
    public static readonly ProcessInfo ObsGrandchild = new(8020, "obs-browser-page.exe", PolicyFixtures.Session, ObsBrowser.Id, 3200);

    public static List<ProcessInfo> Desktop(bool withGame = true) => [.. ChainFixtures.Desktop(withGame), Obs, ObsBrowser, ObsGrandchild];

    private static ProcessSetRule Rule(string app, ProcessSetCores? cores = null, bool children = true, bool enabled = true) =>
        new() { App = app, Cores = cores ?? ProcessSetCores.Efficiency, Children = children, Enabled = enabled };

    private static ProcessSetPlan Plan(params ProcessSetRule[] rules) =>
        ProcessSetPlanner.Plan(PolicyFixtures.I7, rules, Desktop(), ["cs2.exe"]);

    [Fact]
    public void Efficiency_rule_puts_the_app_and_all_its_descendants_on_every_e_core()
    {
        var plan = Plan(Rule("obs64"));

        Assert.Equal([Obs.Id, ObsBrowser.Id, ObsGrandchild.Id], plan.Actions.Select(a => a.Process.Id));
        var action = Assert.IsType<SetDefaultCpuSetsAction>(plan.Actions[0]);
        Assert.Equal(PlanSide.ProcessSet, action.Side);
        Assert.Equal(12, action.CpuSetIds.Count); // 12 E-cores on the i7-14700K, one thread each
        Assert.True(plan.Rules[0].Fits);
        Assert.Equal(3, plan.Rules[0].Processes.Count);
        Assert.Equal(new HashSet<int> { Obs.Id, ObsBrowser.Id, ObsGrandchild.Id }, plan.Owned);
    }

    [Fact]
    public void Performance_rule_gets_all_16_p_core_threads()
    {
        var plan = Plan(Rule("obs64", ProcessSetCores.Performance));

        Assert.Equal(16, Assert.IsType<SetDefaultCpuSetsAction>(plan.Actions[0]).CpuSetIds.Count);
    }

    [Fact]
    public void Custom_layout_uses_the_profile_core_picker()
    {
        var plan = Plan(Rule("obs64", ProcessSetCores.Custom(new GameCores { PerformanceCores = false, EfficiencyClusters = 1 })));

        Assert.Equal(4, Assert.IsType<SetDefaultCpuSetsAction>(plan.Actions[0]).CpuSetIds.Count);
    }

    [Fact]
    public void Without_children_only_the_app_itself_is_taken()
    {
        var plan = Plan(Rule("obs64", children: false));

        Assert.Equal([Obs.Id], plan.Actions.Select(a => a.Process.Id));
    }

    [Fact]
    public void First_rule_in_the_list_owns_a_process()
    {
        var plan = Plan(Rule("obs64", ProcessSetCores.Performance), Rule("obs-browser-page", ProcessSetCores.Efficiency));

        Assert.Equal(3, plan.Rules[0].Processes.Count);
        Assert.Empty(plan.Rules[1].Processes);
        Assert.All(plan.Actions, a => Assert.Equal(16, ((SetDefaultCpuSetsAction)a).CpuSetIds.Count));
    }

    [Fact]
    public void Disabled_rule_takes_nothing()
    {
        var plan = Plan(Rule("obs64", enabled: false));

        Assert.Empty(plan.Actions);
        Assert.Equal("disabled", plan.Rules[0].Problem);
    }

    [Fact]
    public void Rule_that_does_not_fit_the_cpu_is_reported_and_not_applied()
    {
        var plan = Plan(Rule("obs64", ProcessSetCores.Custom(new GameCores { PerformanceCores = false, EfficiencyClusters = 9 })));

        Assert.Empty(plan.Actions);
        Assert.False(plan.Rules[0].Fits);
        Assert.StartsWith("does not fit this CPU", plan.Rules[0].Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Processes_in_session_0_are_never_matched()
    {
        var plan = Plan(Rule("steamservice"));

        Assert.Empty(plan.Actions);
    }

    [Fact]
    public void A_game_of_an_enabled_profile_and_its_children_are_never_taken()
    {
        // A rule on explorer with children reaches everything, the game included: the game keeps one owner.
        var plan = Plan(Rule("explorer", ProcessSetCores.Performance));

        Assert.Contains(plan.Skipped, s => s.Process.Id == Cs2.Id && s.Reason == SkipReason.GameOfProfile);
        Assert.DoesNotContain(plan.Actions, a => a.Process.Id is 7000 or 7100);
        Assert.Contains(plan.Actions, a => a.Process.Id == Discord.Id);
        Assert.Contains(plan.Skipped, s => s.Process.Id == Steam.Id && s.Reason == SkipReason.NeverTouch);
    }

    [Fact]
    public void A_reused_parent_id_does_not_make_a_child()
    {
        // Created before obs64: its parent ID points at an older process that had the same ID.
        var stranger = new ProcessInfo(8100, "notepad.exe", PolicyFixtures.Session, Obs.Id, 2500);
        var plan = ProcessSetPlanner.Plan(PolicyFixtures.I7, [Rule("obs64")], [.. Desktop(), stranger], []);

        Assert.DoesNotContain(plan.Actions, a => a.Process.Id == stranger.Id);
    }
}
