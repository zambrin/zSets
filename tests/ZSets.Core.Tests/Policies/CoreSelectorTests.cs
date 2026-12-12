using ZSets.Core.Policies;
using ZSets.Core.Tests.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class CoreSelectorTests
{
    private static readonly int[] PCoreThreads = [.. Enumerable.Range(0, 16)];
    private static readonly int[] PCorePrimaries = [0, 2, 4, 6, 8, 10, 12, 14];
    private static readonly int[] AllECoreThreads = [.. Enumerable.Range(16, 12)];
    private static readonly int[] FavoredThreads = [8, 9, 10, 11];
    private static readonly int[] Siblings = [1, 3, 5, 7, 9, 11, 13, 15];

    [Fact]
    public void P_cores_with_SMT_give_the_game_16_logical_processors_on_8_cores()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores());

        Assert.Equal(PCoreThreads, Lps(game));
        Assert.Equal(16, game.LogicalProcessorCount);
        Assert.Equal(8, game.PhysicalCoreCount);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (uint)(0x100 + i)), game.CpuSetIds);
    }

    [Fact]
    public void No_SMT_gives_the_game_one_thread_per_P_core()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { Smt = SmtUse.OneThreadPerCore });

        Assert.Equal(PCorePrimaries, Lps(game));
        Assert.Equal(8, game.LogicalProcessorCount);
        Assert.Equal(8, game.PhysicalCoreCount);
    }

    [Fact]
    public void Skip_first_core_leaves_logical_0_and_1_out_of_the_game()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { SkipFirstCore = true });

        Assert.Equal(Enumerable.Range(2, 14), Lps(game));
        Assert.Equal(7, game.PhysicalCoreCount);
    }

    [Fact]
    public void Skip_first_core_without_SMT_gives_seven_primaries()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { SkipFirstCore = true, Smt = SmtUse.OneThreadPerCore });

        Assert.Equal(PCorePrimaries.Skip(1), Lps(game));
    }

    [Fact]
    public void Skip_first_core_does_nothing_when_the_game_has_no_core_0()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { PerformanceCores = false, EfficiencyClusters = 1, SkipFirstCore = true });

        Assert.Equal(Enumerable.Range(16, 4), Lps(game));
    }

    [Fact]
    public void P_plus_2_E_clusters_gives_the_game_24_logical_processors()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { EfficiencyClusters = 2 });

        Assert.Equal(Enumerable.Range(0, 24), Lps(game));
        Assert.Equal(24, game.LogicalProcessorCount);
        Assert.Equal(16, game.PhysicalCoreCount);
    }

    [Fact]
    public void Background_after_P_cores_is_every_E_core()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores());
        var bg = CoreSelector.SelectBackground(I7, game, new BackgroundRules());

        Assert.Equal(AllECoreThreads, Lps(bg));
        Assert.Equal(12, bg.PhysicalCoreCount);
    }

    [Fact]
    public void Background_after_no_SMT_game_excludes_the_idle_SMT_siblings()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { Smt = SmtUse.OneThreadPerCore });
        var bg = CoreSelector.SelectBackground(I7, game, new BackgroundRules());

        Assert.Equal(AllECoreThreads, Lps(bg));
        foreach (var sibling in Siblings)
        {
            Assert.DoesNotContain(sibling, Lps(game));
            Assert.DoesNotContain(sibling, Lps(bg));
        }
    }

    [Fact]
    public void Background_after_P_plus_2_E_clusters_is_the_last_cluster()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { EfficiencyClusters = 2 });
        var bg = CoreSelector.SelectBackground(I7, game, new BackgroundRules());

        Assert.Equal([24, 25, 26, 27], Lps(bg));
        Assert.Equal([16, 17, 18, 19], CoreNumbers(bg));
    }

    [Fact]
    public void Background_can_be_narrowed_to_the_last_E_cluster()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores());
        var bg = CoreSelector.SelectBackground(I7, game, new BackgroundRules { EfficiencyClusters = 1 });

        Assert.Equal([24, 25, 26, 27], Lps(bg));
    }

    [Fact]
    public void Background_never_gets_the_favored_cores_even_when_the_game_leaves_them()
    {
        // A game on E-cores only leaves the P-cores free, but P4 and P5 (logical 8-11) still never get background.
        var game = CoreSelector.SelectGame(I7, new GameCores { PerformanceCores = false, EfficiencyClusters = 1 });
        var bg = CoreSelector.SelectBackground(I7, game, new BackgroundRules());

        Assert.All(FavoredThreads, lp => Assert.DoesNotContain(lp, Lps(bg)));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 24, 25, 26, 27], Lps(bg));
    }

    [Fact]
    public void Asking_for_more_E_clusters_than_exist_fails()
    {
        var ex = Assert.Throws<PolicyException>(() => CoreSelector.SelectGame(I7, new GameCores { EfficiencyClusters = 4 }));
        Assert.Contains("has 3", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Background_fails_when_the_game_takes_every_cluster()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { EfficiencyClusters = 3 });
        Assert.Throws<PolicyException>(() => CoreSelector.SelectBackground(I7, game, new BackgroundRules()));
    }

    [Fact]
    public void Background_fails_when_fewer_free_clusters_than_asked()
    {
        var game = CoreSelector.SelectGame(I7, new GameCores { EfficiencyClusters = 2 });
        Assert.Throws<PolicyException>(() => CoreSelector.SelectBackground(I7, game, new BackgroundRules { EfficiencyClusters = 2 }));
    }

    [Fact]
    public void P_cores_on_a_uniform_CPU_fail_with_a_clear_message()
    {
        var uniform = ZSets.Core.Topology.TopologyBuilder.Build(Fixtures.Uniform(16, llcDomains: 2));
        var ex = Assert.Throws<PolicyException>(() => CoreSelector.SelectGame(uniform, new GameCores()));
        Assert.Contains("not hybrid", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void I7_14700K_has_three_E_clusters_in_order()
    {
        var clusters = CoreSelector.EfficiencyClusters(I7);
        Assert.Equal(3, clusters.Count);
        Assert.Equal([8, 9, 10, 11], clusters[0].CoreNumbers);
        Assert.Equal([16, 17, 18, 19], clusters[2].CoreNumbers);
    }
}
