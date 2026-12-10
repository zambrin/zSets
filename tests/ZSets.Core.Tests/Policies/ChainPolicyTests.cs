using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.ChainFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class ChainPolicyTests
{
    private static PolicyPlan PlanChain(PolicyKind policy, ChainRules? chain = null, bool withGame = true, params string[] neverTouch)
    {
        var profile = PolicyFixtures.Profile(policy, neverTouch: neverTouch);
        profile.Chain = chain ?? new ChainRules();
        return PolicyEngine.Plan(PolicyFixtures.I7, profile, ChainFixtures.Desktop(withGame), PolicyFixtures.Session);
    }

    private static Dictionary<string, PlanSide> CpuSetSides(PolicyPlan plan) =>
        plan.Actions.OfType<SetDefaultCpuSetsAction>().ToDictionary(a => $"{a.Process.Name}:{a.Process.Id}", a => a.Side);

    [Fact]
    public void Game_puts_the_whole_chain_on_the_game_cores_and_nothing_else()
    {
        var plan = PlanChain(PolicyKind.Game);

        Assert.Equal(
            new Dictionary<string, PlanSide>
            {
                ["steam.exe:6200"] = PlanSide.Game,
                ["steamwebhelper.exe:6210"] = PlanSide.Game,
                ["steamwebhelper.exe:6220"] = PlanSide.Game,
                ["cs2.exe:7000"] = PlanSide.Game,
                ["crashhandler.exe:7100"] = PlanSide.Game,
            },
            CpuSetSides(plan));
        Assert.All(plan.Actions, a => Assert.IsType<SetDefaultCpuSetsAction>(a));
        Assert.All(plan.Actions.Cast<SetDefaultCpuSetsAction>(), a => Assert.Equal(16, a.CpuSetIds.Count));
        // The overlay is protected for its own reason (AudioVideoInput), chain or not.
        Assert.Contains(plan.Skipped, s => s.Process == GameOverlay && s.Reason == SkipReason.NeverTouch);
    }

    [Fact]
    public void Inverse_leaves_the_chain_free_and_moves_the_rest()
    {
        var plan = PlanChain(PolicyKind.Inverse);

        Assert.Equal(
            new Dictionary<string, PlanSide>
            {
                ["Discord.exe:6000"] = PlanSide.Background,
                ["Discord.exe:6010"] = PlanSide.Background,
                ["chrome.exe:6100"] = PlanSide.Background,
                ["userinit.exe:1900"] = PlanSide.Background,
                ["explorer.exe:2000"] = PlanSide.Background,
            },
            CpuSetSides(plan));
        foreach (var p in new[] { Steam, WebHelper, WebHelperGpu, Cs2Child })
        {
            Assert.Contains(plan.Skipped, s => s.Process == p && s.Reason == SkipReason.GameChain);
        }

        Assert.Contains(plan.Skipped, s => s.Process == Cs2 && s.Reason == SkipReason.Game);
    }

    [Fact]
    public void Mixed_splits_the_desktop_with_no_process_on_both_sides()
    {
        var plan = PlanChain(PolicyKind.InverseAndGame);
        var sides = CpuSetSides(plan);

        Assert.Equal(PlanSide.Game, sides["steam.exe:6200"]);
        Assert.Equal(PlanSide.Game, sides["cs2.exe:7000"]);
        Assert.Equal(PlanSide.Background, sides["chrome.exe:6100"]);
        Assert.Equal(PlanSide.Background, sides["explorer.exe:2000"]);
        Assert.Equal(plan.Actions.OfType<SetDefaultCpuSetsAction>().Count(), sides.Count);
        // Chain members never get EcoQoS or a priority change.
        Assert.DoesNotContain(plan.Actions, a => a is not SetDefaultCpuSetsAction && plan.Chain.Find(a.Process.Id) is not null);
    }

    [Fact]
    public void Steam_without_the_game_stays_protected()
    {
        foreach (var policy in Enum.GetValues<PolicyKind>())
        {
            var plan = PlanChain(policy, withGame: false);

            Assert.Empty(plan.Chain.Members);
            Assert.DoesNotContain(plan.Actions, a => a.Process.Name.StartsWith("steam", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Chains_off_keeps_the_old_behavior()
    {
        var plan = PlanChain(PolicyKind.Game, new ChainRules { Enabled = false });

        var action = Assert.Single(plan.Actions);
        Assert.Equal(Cs2, action.Process);
        Assert.Contains(plan.Skipped, s => s.Process == Steam && s.Reason == SkipReason.NeverTouch);
    }

    [Fact]
    public void Profile_never_touch_still_wins_inside_the_chain()
    {
        var plan = PlanChain(PolicyKind.Game, neverTouch: "steamwebhelper");

        Assert.DoesNotContain(plan.Actions, a => a.Process.Name == "steamwebhelper.exe");
        Assert.Contains(plan.Skipped, s => s.Process == WebHelper && s.Reason == SkipReason.ProfileNeverTouch);
    }

    [Fact]
    public void Report_shows_the_chain()
    {
        var text = PlanReport.Format(PlanChain(PolicyKind.Game));

        Assert.Contains("Chain       6 process(es): steam.exe (6200) [launcher] → cs2.exe (7000) · 1 child process(es) · 3 launcher helper(s)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_launcher_is_a_warning()
    {
        var plan = PolicyFixtures.Plan(PolicyFixtures.Profile(PolicyKind.Inverse)); // the old fixture has no parent IDs

        Assert.Contains(plan.Warnings, w => w.StartsWith("No known launcher", StringComparison.Ordinal));
        Assert.DoesNotContain(PlanChain(PolicyKind.Inverse).Warnings, w => w.StartsWith("No known launcher", StringComparison.Ordinal));
    }
}
