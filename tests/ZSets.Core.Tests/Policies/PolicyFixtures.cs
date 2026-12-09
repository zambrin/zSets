using ZSets.Core.Policies;
using ZSets.Core.Topology;

namespace ZSets.Core.Tests.Policies;

internal static class PolicyFixtures
{
    public static readonly CpuTopology I7 = TopologyBuilder.Build(Fixtures.I7_14700K());

    public const int Session = 1;

    public static readonly ProcessInfo Cs2 = new(5000, "cs2.exe", Session);
    public static readonly ProcessInfo Discord = new(6000, "Discord.exe", Session);
    public static readonly ProcessInfo Chrome = new(6100, "chrome.exe", Session);
    public static readonly ProcessInfo Steam = new(6200, "steam.exe", Session);
    public static readonly ProcessInfo SearchIndexer = new(900, "SearchIndexer.exe", 0);

    /// <summary>A small but realistic desktop: kernel, Windows core, audio, peripherals, anti-cheat, apps and the game.</summary>
    public static IReadOnlyList<ProcessInfo> Desktop(bool withGame = true)
    {
        List<ProcessInfo> list =
        [
            new(0, "Idle", 0),
            new(4, "System", 0),
            new(140, "Registry", 0),
            new(600, "csrss.exe", 0),
            new(700, "csrss.exe", Session),
            new(800, "svchost.exe", 0),
            new(810, "svchost.exe", Session),
            new(1200, "dwm.exe", Session),
            new(1300, "audiodg.exe", 0),
            new(1400, "WUDFHost.exe", 0),
            new(1500, "lghub_agent.exe", Session),
            new(1600, "EasyAntiCheat.exe", 0),
            new(1700, "PresentMon.exe", Session),
            new(1800, "zsets.exe", Session),
            new(2000, "explorer.exe", Session),
            SearchIndexer,
            Discord,
            Chrome,
            Steam,
        ];
        if (withGame)
        {
            list.Add(Cs2);
        }

        return list;
    }

    public static Profile Profile(PolicyKind policy, GameCores? game = null, BackgroundRules? background = null, params string[] neverTouch) =>
        new()
        {
            Name = "test",
            Executables = ["cs2.exe"],
            Policy = policy,
            GameCores = game ?? new GameCores(),
            Background = background ?? new BackgroundRules(),
            NeverTouch = neverTouch,
        };

    public static PolicyPlan Plan(Profile profile, IReadOnlyList<ProcessInfo>? processes = null) =>
        PolicyEngine.Plan(I7, profile, processes ?? Desktop(), Session);

    public static int[] Lps(CoreAssignment a) => [.. a.LogicalProcessors.Select(lp => (int)lp.Ref.Index)];

    public static int[] CoreNumbers(CoreAssignment a) => [.. a.Cores.Select(c => c.Number)];
}
