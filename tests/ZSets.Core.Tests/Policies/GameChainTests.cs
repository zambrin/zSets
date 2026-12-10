using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.ChainFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class GameChainTests
{
    [Fact]
    public void Steam_game_chain_matches_the_process_tree()
    {
        var chain = Build(Desktop());

        Assert.Equal(
            new Dictionary<string, ChainRole>
            {
                ["steam.exe:6200"] = ChainRole.Launcher,
                ["steamwebhelper.exe:6210"] = ChainRole.LauncherChild,
                ["steamwebhelper.exe:6220"] = ChainRole.LauncherChild,
                ["gameoverlayui64.exe:6230"] = ChainRole.LauncherChild,
                ["cs2.exe:7000"] = ChainRole.Game,
                ["crashhandler.exe:7100"] = ChainRole.Descendant,
            },
            Roles(chain));
        Assert.Equal([Steam], chain.Launchers);
        Assert.Equal([6200, 6210, 6220, 6230, 7000, 7100], chain.Members.Select(m => m.Process.Id));
    }

    [Fact]
    public void Shell_session_services_and_unrelated_apps_never_join()
    {
        var chain = Build(Desktop());

        foreach (var p in new[] { Explorer, Userinit, Winlogon, Wininit, Services, SteamService, Discord, DiscordChild, Chrome, Audiodg })
        {
            Assert.Null(chain.Find(p.Id));
        }
    }

    [Fact]
    public void Launcher_tree_can_be_left_out()
    {
        var chain = Build(Desktop(), new ChainRules { IncludeLauncherTree = false });

        Assert.Equal([Steam.Id, Cs2.Id, Cs2Child.Id], chain.Members.Select(m => m.Process.Id));
        Assert.Null(chain.Find(WebHelper.Id));
    }

    [Fact]
    public void Turned_off_or_game_not_running_gives_an_empty_chain()
    {
        Assert.Empty(Build(Desktop(), new ChainRules { Enabled = false }).Members);
        Assert.Empty(Build(Desktop(withGame: false)).Members);
    }

    [Fact]
    public void Without_a_known_launcher_the_walk_stops_below_the_shell()
    {
        var bootstrap = new ProcessInfo(6500, "Launcher.exe", 1, Explorer.Id, 1500);
        var game = Cs2 with { ParentId = bootstrap.Id };
        List<ProcessInfo> processes = [.. Desktop().Where(p => p.Id != Cs2.Id), bootstrap, game];

        var chain = Build(processes);

        Assert.Equal(ChainRole.Ancestor, chain.Find(bootstrap.Id)!.Role);
        Assert.Null(chain.Find(Explorer.Id));
        Assert.Empty(chain.Launchers);
        Assert.Null(chain.Find(Steam.Id));
    }

    [Fact]
    public void Profiles_can_name_extra_launchers()
    {
        var bootstrap = new ProcessInfo(6500, "MyStore.exe", 1, Explorer.Id, 1500);
        var helper = new ProcessInfo(6510, "MyStoreHelper.exe", 1, bootstrap.Id, 1600);
        var game = Cs2 with { ParentId = bootstrap.Id };
        List<ProcessInfo> processes = [.. Desktop().Where(p => p.Id != Cs2.Id), bootstrap, helper, game];

        var chain = Build(processes, new ChainRules { Launchers = ["mystore"] });

        Assert.Equal(ChainRole.Launcher, chain.Find(bootstrap.Id)!.Role);
        Assert.Equal(ChainRole.LauncherChild, chain.Find(helper.Id)!.Role);
    }

    [Fact]
    public void A_reused_parent_ID_is_not_followed()
    {
        // The game's real parent exited and its ID now belongs to a newer process.
        var impostor = new ProcessInfo(6600, "notepad.exe", 1, Explorer.Id, 5000);
        var orphan = Cs2 with { ParentId = impostor.Id };
        var reusedChild = new ProcessInfo(7200, "child.exe", 1, Cs2.Id, 1); // older than cs2: its parent was another process
        List<ProcessInfo> processes = [.. Desktop().Where(p => p.Id != Cs2.Id), impostor, orphan, reusedChild];

        var chain = Build(processes);

        Assert.Null(chain.Find(impostor.Id));
        Assert.Null(chain.Find(reusedChild.Id));
        Assert.Equal(ChainRole.Descendant, chain.Find(Cs2Child.Id)!.Role);
    }

    [Fact]
    public void The_walk_up_stays_in_the_game_session()
    {
        var steamInService = Steam with { SessionId = 0 };
        List<ProcessInfo> processes = [.. Desktop().Where(p => p.Id != Steam.Id), steamInService];

        var chain = Build(processes);

        Assert.Null(chain.Find(Steam.Id));
        Assert.Empty(chain.Launchers);
    }

    [Fact]
    public void Parent_loops_end()
    {
        var a = new ProcessInfo(9000, "a.exe", 1, 9001, 0);
        var b = new ProcessInfo(9001, "b.exe", 1, 9000, 0);
        var game = new ProcessInfo(9002, "cs2.exe", 1, 9000, 0);

        var chain = Build([a, b, game]);

        Assert.Equal(3, chain.Members.Count);
    }

    [Fact]
    public void Steam_is_a_launcher_but_its_helpers_are_not()
    {
        Assert.Contains("steam", GameChain.KnownLaunchers);
        Assert.DoesNotContain(GameChain.KnownLaunchers, l => ProcessNamePattern.Matches(l, "steamwebhelper.exe"));
    }
}
