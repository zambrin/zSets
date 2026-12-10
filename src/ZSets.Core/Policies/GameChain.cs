namespace ZSets.Core.Policies;

/// <summary>Why a process belongs to the game chain.</summary>
public enum ChainRole
{
    /// <summary>A process that matches the profile's executables.</summary>
    Game,
    /// <summary>A process between the game and the launcher (or the shell) that started it, such as a bootstrapper.</summary>
    Ancestor,
    /// <summary>The known store or launcher where the walk up stopped, such as <c>steam.exe</c>.</summary>
    Launcher,
    /// <summary>A descendant of the launcher that is not under the game, such as <c>steamwebhelper.exe</c>.</summary>
    LauncherChild,
    /// <summary>A descendant of the game.</summary>
    Descendant,
}

/// <summary>One process of the game chain.</summary>
/// <param name="Process">The process.</param>
/// <param name="Role">Why it is in the chain.</param>
public sealed record ChainMember(ProcessInfo Process, ChainRole Role);

/// <summary>
/// The processes that run the game: the game itself, the ancestry that launched it up to a known launcher (the
/// ceiling), the launcher's own helpers and every descendant of the game (ADR-0014). Policies treat it as one unit.
/// </summary>
public sealed class GameChain
{
    private readonly Dictionary<int, ChainMember> _byId;

    private GameChain(IReadOnlyList<ChainMember> members, IReadOnlyList<ProcessInfo> launchers)
    {
        Members = members;
        Launchers = launchers;
        _byId = members.ToDictionary(m => m.Process.Id);
    }

    /// <summary>A chain with no process (game not running, or chains turned off).</summary>
    public static GameChain Empty { get; } = new([], []);

    /// <summary>Every member, ordered by process ID.</summary>
    public IReadOnlyList<ChainMember> Members { get; }

    /// <summary>Launchers where the walk up stopped; empty when no known launcher started the game.</summary>
    public IReadOnlyList<ProcessInfo> Launchers { get; }

    /// <summary>Finds the member with this process ID.</summary>
    /// <param name="processId">Process ID.</param>
    /// <returns>The member, or null when the process is not in the chain.</returns>
    public ChainMember? Find(int processId) => _byId.GetValueOrDefault(processId);

    /// <summary>
    /// Launchers zSets recognizes as the top of a game chain. The walk up stops at the first one and includes it.
    /// Profiles can add more with <see cref="ChainRules.Launchers"/>.
    /// </summary>
    public static IReadOnlyList<string> KnownLaunchers { get; } =
    [
        "steam",
        "EpicGamesLauncher",
        "Battle.net",
        "EADesktop",
        "EALauncher",
        "GalaxyClient",
        "UbisoftConnect",
        "upc",
        "RiotClientServices",
        "XboxPcApp",
        "GameLaunchHelper", // Xbox app / Microsoft Store games
    ];

    /// <summary>
    /// Shell and session processes. The walk up stops before them and never includes them: they host the whole desktop,
    /// not the game.
    /// </summary>
    public static IReadOnlyList<string> Boundaries { get; } =
    [
        "explorer",
        "sihost",
        "userinit",
        "winlogon",
        "wininit",
        "services",
        "svchost",
        "csrss",
        "smss",
        "System",
        "Idle",
        "RuntimeBroker",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
    ];

    /// <summary>Builds the chain of the running game.</summary>
    /// <param name="processes">Every running process, with parent IDs and creation times.</param>
    /// <param name="gameProcesses">The processes that match the game's executables.</param>
    /// <param name="rules">The profile's chain rules.</param>
    /// <returns>The chain; <see cref="Empty"/> when the game is not running or chains are off.</returns>
    public static GameChain Build(IReadOnlyList<ProcessInfo> processes, IReadOnlyList<ProcessInfo> gameProcesses, ChainRules rules)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(gameProcesses);
        ArgumentNullException.ThrowIfNull(rules);
        if (!rules.Enabled || gameProcesses.Count == 0)
        {
            return Empty;
        }

        var byId = new Dictionary<int, ProcessInfo>();
        foreach (var p in processes)
        {
            byId.TryAdd(p.Id, p);
        }

        var children = new Dictionary<int, List<ProcessInfo>>();
        foreach (var p in processes)
        {
            if (byId.TryGetValue(p.ParentId, out var parent) && IsParentOf(parent, p))
            {
                if (!children.TryGetValue(parent.Id, out var list))
                {
                    children[parent.Id] = list = [];
                }

                list.Add(p);
            }
        }

        var roles = new Dictionary<int, ChainMember>();
        foreach (var game in gameProcesses)
        {
            roles[game.Id] = new ChainMember(game, ChainRole.Game);
        }

        // Up: from each game process to the launcher (included) or the shell (excluded).
        var launchers = new List<ProcessInfo>();
        foreach (var game in gameProcesses)
        {
            var current = game;
            for (var depth = 0; depth < 32; depth++)
            {
                if (!byId.TryGetValue(current.ParentId, out var parent)
                    || !IsParentOf(parent, current)
                    || parent.SessionId != game.SessionId
                    || ProcessNamePattern.FirstMatch(Boundaries, parent.Name) is not null
                    || roles.ContainsKey(parent.Id))
                {
                    break;
                }

                if (IsLauncher(parent, rules))
                {
                    roles[parent.Id] = new ChainMember(parent, ChainRole.Launcher);
                    launchers.Add(parent);
                    break;
                }

                roles[parent.Id] = new ChainMember(parent, ChainRole.Ancestor);
                current = parent;
            }
        }

        // Down: the game's descendants first, so a process under both the game and the launcher counts as the game's.
        AddDescendants(gameProcesses, ChainRole.Descendant);
        if (rules.IncludeLauncherTree)
        {
            AddDescendants(launchers, ChainRole.LauncherChild);
        }

        var members = roles.Values.OrderBy(m => m.Process.Id).ToList();
        return new GameChain(members, [.. launchers.OrderBy(l => l.Id)]);

        void AddDescendants(IEnumerable<ProcessInfo> roots, ChainRole role)
        {
            var queue = new Queue<ProcessInfo>(roots);
            while (queue.TryDequeue(out var node))
            {
                if (!children.TryGetValue(node.Id, out var list))
                {
                    continue;
                }

                foreach (var child in list)
                {
                    if (roles.TryAdd(child.Id, new ChainMember(child, role)))
                    {
                        queue.Enqueue(child);
                    }
                }
            }
        }
    }

    /// <summary>
    /// True when <paramref name="parent"/> really created <paramref name="child"/>: the IDs link up and the parent is
    /// older. Windows keeps a child's parent ID after the parent exits, and the ID can be reused by a newer process.
    /// </summary>
    /// <param name="parent">Candidate parent.</param>
    /// <param name="child">Child.</param>
    /// <returns>True when the link is real.</returns>
    public static bool IsParentOf(ProcessInfo parent, ProcessInfo child)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(child);
        if (child.ParentId != parent.Id || parent.Id == child.Id || parent.Id is 0 or 4)
        {
            return false;
        }

        // Unknown times (0) cannot prove reuse; the Windows lister always fills them in.
        return parent.CreationTime == 0 || child.CreationTime == 0 || parent.CreationTime <= child.CreationTime;
    }

    private static bool IsLauncher(ProcessInfo process, ChainRules rules) =>
        ProcessNamePattern.FirstMatch(KnownLaunchers, process.Name) is not null
        || ProcessNamePattern.FirstMatch(rules.Launchers, process.Name) is not null;
}
