using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Policies;

/// <summary>
/// The CS2 desktop of the lab as Process Lasso shows it (2026-12-10): explorer → steam → cs2, Steam's web helpers under
/// Steam, apps under explorer. Creation times are FILETIME ticks; only their order matters.
/// </summary>
internal static class ChainFixtures
{
    public static readonly ProcessInfo Wininit = new(560, "wininit.exe", 0, 400, 100);
    public static readonly ProcessInfo Services = new(640, "services.exe", 0, 560, 110);
    public static readonly ProcessInfo SteamService = new(3100, "steamservice.exe", 0, 640, 900);
    public static readonly ProcessInfo Winlogon = new(690, "winlogon.exe", Session, 520, 120);
    public static readonly ProcessInfo Userinit = new(1900, "userinit.exe", Session, 690, 200); // exits in real life; kept to test the boundary
    public static readonly ProcessInfo Explorer = new(2000, "explorer.exe", Session, 1900, 300);
    public static readonly ProcessInfo Steam = new(6200, "steam.exe", Session, 2000, 1000);
    public static readonly ProcessInfo WebHelper = new(6210, "steamwebhelper.exe", Session, 6200, 1100);
    public static readonly ProcessInfo WebHelperGpu = new(6220, "steamwebhelper.exe", Session, 6210, 1200);
    public static readonly ProcessInfo GameOverlay = new(6230, "gameoverlayui64.exe", Session, 6200, 1300);
    public static readonly ProcessInfo Cs2 = new(7000, "cs2.exe", Session, 6200, 2000);
    public static readonly ProcessInfo Cs2Child = new(7100, "crashhandler.exe", Session, 7000, 2100);
    public static readonly ProcessInfo Discord = new(6000, "Discord.exe", Session, 2000, 500);
    public static readonly ProcessInfo DiscordChild = new(6010, "Discord.exe", Session, 6000, 510);
    public static readonly ProcessInfo Chrome = new(6100, "chrome.exe", Session, 2000, 600);
    public static readonly ProcessInfo Audiodg = new(1300, "audiodg.exe", 0, 800, 400);

    public static List<ProcessInfo> Desktop(bool withGame = true)
    {
        List<ProcessInfo> list =
        [
            new(0, "Idle", 0),
            new(4, "System", 0, 0, 10),
            Wininit,
            Services,
            SteamService,
            Winlogon,
            Userinit,
            Explorer,
            Audiodg,
            Discord,
            DiscordChild,
            Chrome,
            Steam,
            WebHelper,
            WebHelperGpu,
            GameOverlay,
        ];
        if (withGame)
        {
            list.Add(Cs2);
            list.Add(Cs2Child);
        }

        return list;
    }

    public static GameChain Build(IReadOnlyList<ProcessInfo> processes, ChainRules? rules = null) =>
        GameChain.Build(processes, [.. processes.Where(p => p.Name == "cs2.exe")], rules ?? new ChainRules());

    public static Dictionary<string, ChainRole> Roles(GameChain chain) =>
        chain.Members.ToDictionary(m => $"{m.Process.Name}:{m.Process.Id}", m => m.Role);
}
