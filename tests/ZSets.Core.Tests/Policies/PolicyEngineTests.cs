using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class PolicyEngineTests
{
    private static readonly int[] Favored = [8, 9, 10, 11];
    private static readonly int[] Siblings = [1, 3, 5, 7, 9, 11, 13, 15];

    private static IEnumerable<PolicyAction> ActionsOn(PolicyPlan plan, ProcessInfo process) =>
        plan.Actions.Where(a => a.Process == process);

    [Fact]
    public void Game_policy_sets_only_the_CPU_Set_of_the_game()
    {
        var plan = Plan(Profile(PolicyKind.Game));

        var action = Assert.Single(plan.Actions);
        var cpuSets = Assert.IsType<SetDefaultCpuSetsAction>(action);
        Assert.Equal(Cs2, cpuSets.Process);
        Assert.Equal(PlanSide.Game, cpuSets.Side);
        Assert.Equal(16, cpuSets.CpuSetIds.Count);
        Assert.Null(plan.Background);
        Assert.True(plan.SteersGame);
        Assert.False(plan.SteersBackground);
    }

    [Fact]
    public void Inverse_policy_never_touches_the_game()
    {
        var plan = Plan(Profile(PolicyKind.Inverse));

        Assert.Empty(ActionsOn(plan, Cs2));
        Assert.Equal([Cs2], plan.GameProcesses);
        Assert.Contains(plan.Skipped, s => s.Process == Cs2 && s.Reason == SkipReason.Game);
        Assert.False(plan.SteersGame);
    }

    [Theory]
    [InlineData(PolicyKind.Inverse)]
    [InlineData(PolicyKind.InverseAndGame)]
    public void Background_policies_account_for_every_process(PolicyKind policy)
    {
        // The Game policy ignores background processes, so only these two must list each process once.
        var plan = Plan(Profile(policy));
        var acted = plan.Actions.Select(a => a.Process).Distinct().ToList();

        Assert.Equal(Desktop().Count, acted.Count + plan.Skipped.Count);
        Assert.Empty(acted.Intersect(plan.Skipped.Select(s => s.Process)));
    }

    [Fact]
    public void Inverse_policy_moves_background_to_E_cores_with_EcoQoS_and_BelowNormal()
    {
        var plan = Plan(Profile(PolicyKind.Inverse));

        var discord = ActionsOn(plan, Discord).ToList();
        Assert.Equal(3, discord.Count);
        var cpuSets = Assert.IsType<SetDefaultCpuSetsAction>(discord[0]);
        Assert.Equal(PlanSide.Background, cpuSets.Side);
        Assert.Equal(Enumerable.Range(16, 12).Select(i => (uint)(0x100 + i)), cpuSets.CpuSetIds);
        Assert.IsType<SetEcoQoSAction>(discord[1]);
        Assert.Equal(BackgroundPriority.BelowNormal, Assert.IsType<SetPriorityAction>(discord[2]).Priority);
    }

    [Fact]
    public void Inverse_policy_steers_apps_in_the_game_session_only()
    {
        var plan = Plan(Profile(PolicyKind.Inverse));

        var steered = plan.Actions.Select(a => a.Process.Name).Distinct().Order().ToList();
        Assert.Equal(["chrome.exe", "Discord.exe", "explorer.exe"], steered);
        Assert.Contains(plan.Skipped, s => s.Process == Steam && s.Reason == SkipReason.NeverTouch);
        Assert.Contains(plan.Skipped, s => s.Process == SearchIndexer && s.Reason == SkipReason.OtherSession);
    }

    [Fact]
    public void Inverse_policy_includes_services_only_when_asked()
    {
        var plan = Plan(Profile(PolicyKind.Inverse, background: new BackgroundRules { IncludeServices = true }));

        Assert.NotEmpty(ActionsOn(plan, SearchIndexer));
    }

    [Fact]
    public void Inverse_and_game_policy_steers_both_sides_without_overlap()
    {
        var plan = Plan(Profile(PolicyKind.InverseAndGame));

        var game = Assert.IsType<SetDefaultCpuSetsAction>(Assert.Single(ActionsOn(plan, Cs2)));
        var bg = Assert.IsType<SetDefaultCpuSetsAction>(ActionsOn(plan, Discord).First());
        Assert.Empty(game.CpuSetIds.Intersect(bg.CpuSetIds));
        Assert.Equal(game, plan.Actions[0]); // the game is steered first
    }

    [Fact]
    public void Inverse_and_game_with_no_SMT_leaves_siblings_to_nobody()
    {
        var plan = Plan(Profile(PolicyKind.InverseAndGame, new GameCores { Smt = SmtUse.OneThreadPerCore }));

        var used = plan.Actions.OfType<SetDefaultCpuSetsAction>().SelectMany(a => a.CpuSetIds).ToHashSet();
        foreach (var sibling in Siblings)
        {
            Assert.DoesNotContain((uint)(0x100 + sibling), used);
        }

        Assert.Equal(8, plan.Game.LogicalProcessorCount);
    }

    [Fact]
    public void P_plus_2_E_clusters_puts_the_game_on_24_threads_and_background_on_the_last_cluster()
    {
        var plan = Plan(Profile(PolicyKind.InverseAndGame, new GameCores { EfficiencyClusters = 2 }));

        Assert.Equal(24, plan.Game.LogicalProcessorCount);
        Assert.Equal([24, 25, 26, 27], Lps(plan.Background!));
    }

    [Fact]
    public void Favored_cores_never_get_background_in_any_layout()
    {
        GameCores[] layouts =
        [
            new(),
            new() { Smt = SmtUse.OneThreadPerCore },
            new() { EfficiencyClusters = 2 },
            new() { PerformanceCores = false, EfficiencyClusters = 1 },
        ];
        foreach (var layout in layouts)
        {
            var plan = Plan(Profile(PolicyKind.Inverse, layout));
            Assert.All(Favored, lp => Assert.DoesNotContain(lp, Lps(plan.Background!)));
        }
    }

    [Theory]
    [InlineData(PolicyKind.Game)]
    [InlineData(PolicyKind.Inverse)]
    [InlineData(PolicyKind.InverseAndGame)]
    public void Never_touch_processes_get_no_action_under_any_policy(PolicyKind policy)
    {
        var plan = Plan(Profile(policy, background: new BackgroundRules { IncludeServices = true }));

        string[] protectedNames =
        [
            "Idle", "System", "Registry", "csrss.exe", "svchost.exe", "dwm.exe", "audiodg.exe", "WUDFHost.exe",
            "lghub_agent.exe", "EasyAntiCheat.exe", "PresentMon.exe", "zsets.exe",
        ];
        Assert.DoesNotContain(plan.Actions, a => protectedNames.Contains(a.Process.Name));
        Assert.All(protectedNames, name => Assert.Contains(plan.Skipped, s => s.Process.Name == name));
    }

    [Fact]
    public void Never_touch_wins_even_when_a_profile_lists_the_process_as_background()
    {
        var plan = Plan(Profile(PolicyKind.Inverse, background: new BackgroundRules
        {
            Scope = BackgroundScope.Listed,
            Processes = ["audiodg.exe", "dwm.exe", "Discord.exe"],
            IncludeServices = true,
        }));

        Assert.Equal(["Discord.exe"], plan.Actions.Select(a => a.Process.Name).Distinct());
    }

    [Fact]
    public void Profile_never_touch_adds_to_the_built_in_list()
    {
        var plan = Plan(Profile(PolicyKind.Inverse, neverTouch: ["discord*"]));

        Assert.Empty(ActionsOn(plan, Discord));
        Assert.Contains(plan.Skipped, s => s.Process == Discord && s.Reason == SkipReason.ProfileNeverTouch);
    }

    [Fact]
    public void Listed_scope_steers_only_listed_processes()
    {
        var plan = Plan(Profile(PolicyKind.Inverse, background: new BackgroundRules
        {
            Scope = BackgroundScope.Listed,
            Processes = ["chrome", "Discord.exe"],
        }));

        Assert.Equal(["chrome.exe", "Discord.exe"], plan.Actions.Select(a => a.Process.Name).Distinct().Order());
    }

    [Fact]
    public void Background_options_can_turn_off_EcoQoS_and_priority()
    {
        var plan = Plan(Profile(PolicyKind.Inverse, background: new BackgroundRules
        {
            EcoQoS = false,
            Priority = BackgroundPriority.Unchanged,
        }));

        Assert.All(plan.Actions, a => Assert.IsType<SetDefaultCpuSetsAction>(a));
    }

    [Fact]
    public void Game_never_gets_priority_or_EcoQoS()
    {
        foreach (var policy in Enum.GetValues<PolicyKind>())
        {
            var plan = Plan(Profile(policy));
            Assert.All(ActionsOn(plan, Cs2), a => Assert.IsType<SetDefaultCpuSetsAction>(a));
        }
    }

    [Fact]
    public void Every_game_process_matching_the_executables_is_a_game_process()
    {
        var helper = new ProcessInfo(5001, "CS2.EXE", Session);
        var plan = Plan(Profile(PolicyKind.Game), [.. Desktop(), helper]);

        Assert.Equal([Cs2, helper], plan.GameProcesses);
        Assert.Equal(2, plan.Actions.Count);
    }

    [Fact]
    public void Game_not_running_plans_background_in_the_callers_session_and_warns()
    {
        var plan = Plan(Profile(PolicyKind.Inverse), Desktop(withGame: false));

        Assert.Empty(plan.GameProcesses);
        Assert.Equal(Session, plan.SessionId);
        Assert.NotEmpty(ActionsOn(plan, Discord));
        Assert.Contains(plan.Warnings, w => w.Contains("not running", StringComparison.Ordinal));
    }

    [Fact]
    public void Game_policy_warns_about_the_thread_pool_H8()
    {
        var plan = Plan(Profile(PolicyKind.Game));

        Assert.Contains(plan.Warnings, w => w.Contains("starts 19 workers for 16 threads", StringComparison.Ordinal));
    }

    [Fact]
    public void Inverse_policy_has_no_thread_pool_warning()
    {
        var plan = Plan(Profile(PolicyKind.Inverse));

        Assert.DoesNotContain(plan.Warnings, w => w.Contains("still sees", StringComparison.Ordinal));
    }

    [Fact]
    public void Invalid_profiles_are_rejected_by_the_engine()
    {
        var bad = Profile(PolicyKind.Game) with { Executables = ["dwm.exe"] };
        Assert.Throws<PolicyException>(() => Plan(bad));
    }
}
