namespace ZSets.Core.Policies;

/// <summary>One change the applier makes to one process. The engine only describes it; it never calls Windows.</summary>
/// <param name="Process">Target process.</param>
public abstract record PolicyAction(ProcessInfo Process);

/// <summary>Set the process default CPU Set (<c>SetProcessDefaultCpuSets</c>, <c>PROCESS_SET_LIMITED_INFORMATION</c>).</summary>
/// <param name="Process">Target process.</param>
/// <param name="Side">Whether the target is the game or a background process.</param>
/// <param name="CpuSetIds">CPU Set IDs.</param>
public sealed record SetDefaultCpuSetsAction(ProcessInfo Process, PlanSide Side, IReadOnlyList<uint> CpuSetIds) : PolicyAction(Process);

/// <summary>Turn on EcoQoS (<c>ProcessPowerThrottling</c>, execution speed throttled). Background only.</summary>
/// <param name="Process">Target process.</param>
public sealed record SetEcoQoSAction(ProcessInfo Process) : PolicyAction(Process);

/// <summary>Lower the priority class (<c>SetPriorityClass</c>). Background only; never the game (ADR-0005).</summary>
/// <param name="Process">Target process.</param>
/// <param name="Priority">New priority class.</param>
public sealed record SetPriorityAction(ProcessInfo Process, BackgroundPriority Priority) : PolicyAction(Process);

/// <summary>Which side of a policy a process is on.</summary>
public enum PlanSide
{
    /// <summary>The game.</summary>
    Game,
    /// <summary>A background process.</summary>
    Background,
    /// <summary>A process owned by a Process Sets rule (ADR-0019).</summary>
    ProcessSet,
}

/// <summary>Why the engine leaves a process alone.</summary>
public enum SkipReason
{
    /// <summary>Process ID 0 or 4 (Idle, System).</summary>
    Kernel,
    /// <summary>The game itself, under the Inverse policy, which never opens the game.</summary>
    Game,
    /// <summary>A member of the game chain (launcher, helper, child) under the Inverse policy, which leaves it free.</summary>
    GameChain,
    /// <summary>On the built-in never-touch list.</summary>
    NeverTouch,
    /// <summary>On the profile's own never-touch list.</summary>
    ProfileNeverTouch,
    /// <summary>Runs in another Windows session (services) and the profile does not include services.</summary>
    OtherSession,
    /// <summary>The profile only steers listed processes and this one is not listed.</summary>
    NotListed,
    /// <summary>A Process Sets rule owns the process; the rule wins over the game session (ADR-0019).</summary>
    ProcessSetRule,
    /// <summary>The process is a game of an enabled profile, which a Process Sets rule never takes.</summary>
    GameOfProfile,
}

/// <summary>A process the engine leaves alone, and why.</summary>
/// <param name="Process">The process.</param>
/// <param name="Reason">Why.</param>
/// <param name="Detail">The matching rule, when there is one.</param>
public sealed record SkippedProcess(ProcessInfo Process, SkipReason Reason, string? Detail);

/// <summary>
/// The result of <see cref="PolicyEngine.Plan"/>: the cores of each side, the actions to apply in order, the processes
/// left alone and warnings for the user.
/// </summary>
/// <param name="Profile">The profile.</param>
/// <param name="Game">The game's cores. With the Inverse policy these are the cores kept free of background work.</param>
/// <param name="Background">Background cores; null for the Game policy.</param>
/// <param name="GameProcesses">Running processes that match the game's executables.</param>
/// <param name="Chain">The game chain (ADR-0014); empty when the game is not running or the profile turns chains off.</param>
/// <param name="SessionId">The Windows session the background rules apply to.</param>
/// <param name="Actions">Actions, game first.</param>
/// <param name="Skipped">Processes left alone.</param>
/// <param name="Warnings">Things the user should know before applying.</param>
public sealed record PolicyPlan(
    Profile Profile,
    CoreAssignment Game,
    CoreAssignment? Background,
    IReadOnlyList<ProcessInfo> GameProcesses,
    GameChain Chain,
    int SessionId,
    IReadOnlyList<PolicyAction> Actions,
    IReadOnlyList<SkippedProcess> Skipped,
    IReadOnlyList<string> Warnings)
{
    /// <summary>True when the plan steers the game process itself.</summary>
    public bool SteersGame => Profile.Policy is PolicyKind.Game or PolicyKind.InverseAndGame;

    /// <summary>True when the plan steers background processes.</summary>
    public bool SteersBackground => Profile.Policy is PolicyKind.Inverse or PolicyKind.InverseAndGame;
}
