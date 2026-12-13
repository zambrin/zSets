using ZSets.Core.Topology;

namespace ZSets.Core.Policies;

/// <summary>
/// The pure policy engine: topology + profile + process list → <see cref="PolicyPlan"/>. It calls no Windows API, so
/// every decision is unit-tested against fixtures of real CPUs (ADR-0011).
/// </summary>
public static class PolicyEngine
{
    /// <summary>Plans a profile.</summary>
    /// <param name="topology">CPU topology.</param>
    /// <param name="profile">The profile (validated again here).</param>
    /// <param name="processes">Running processes.</param>
    /// <param name="interactiveSessionId">
    /// Session to use for background rules when the game is not running (the caller's own session).
    /// </param>
    /// <param name="leaveAlone">
    /// Processes a Process Sets rule owns (ADR-0019): the rule wins, so they are skipped whatever side they would be on.
    /// The game's own processes are never in it (the planner refuses them), and are planned as usual if they are.
    /// </param>
    /// <returns>The plan.</returns>
    /// <exception cref="PolicyException">The profile is invalid or does not fit the CPU.</exception>
    public static PolicyPlan Plan(
        CpuTopology topology, Profile profile, IReadOnlyList<ProcessInfo> processes, int interactiveSessionId, IReadOnlySet<int>? leaveAlone = null)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(processes);
        ProfileValidator.Validate(profile);

        var game = CoreSelector.SelectGame(topology, profile.GameCores);
        var steersGame = profile.Policy is PolicyKind.Game or PolicyKind.InverseAndGame;
        var steersBackground = profile.Policy is PolicyKind.Inverse or PolicyKind.InverseAndGame;
        var background = steersBackground ? CoreSelector.SelectBackground(topology, game, profile.Background) : null;

        var gameProcesses = processes
            .Where(p => !IsKernel(p) && ProcessNamePattern.FirstMatch(profile.Executables, p.Name) is not null)
            .OrderBy(p => p.Id)
            .ToList();
        var sessionId = gameProcesses.Count > 0 ? gameProcesses[0].SessionId : interactiveSessionId;
        var chain = GameChain.Build(processes, gameProcesses, profile.Chain);

        var gameActions = new List<PolicyAction>();
        var backgroundActions = new List<PolicyAction>();
        var skipped = new List<SkippedProcess>();

        foreach (var process in processes.OrderBy(p => p.Id))
        {
            if (IsKernel(process))
            {
                skipped.Add(new SkippedProcess(process, SkipReason.Kernel, null));
                continue;
            }

            var isGame = gameProcesses.Contains(process);
            if (!isGame && leaveAlone is not null && leaveAlone.Contains(process.Id))
            {
                skipped.Add(new SkippedProcess(process, SkipReason.ProcessSetRule, null));
                continue;
            }

            var member = chain.Find(process.Id);
            if (NeverTouchList.Find(process.Name) is { } entry && !(member is not null && NeverTouchList.AllowsGameChain(entry)))
            {
                skipped.Add(new SkippedProcess(process, SkipReason.NeverTouch, $"{entry.Category}: {entry.Pattern}"));
                continue;
            }

            if (ProcessNamePattern.FirstMatch(profile.NeverTouch, process.Name) is { } own)
            {
                skipped.Add(new SkippedProcess(process, SkipReason.ProfileNeverTouch, own));
                continue;
            }

            if (isGame || member is not null)
            {
                if (steersGame)
                {
                    // Only the CPU Set: no priority, no EcoQoS, nothing else on the game or its chain (ADR-0005).
                    gameActions.Add(new SetDefaultCpuSetsAction(process, PlanSide.Game, game.CpuSetIds));
                }
                else if (isGame)
                {
                    skipped.Add(new SkippedProcess(process, SkipReason.Game, "Inverse policy never opens the game"));
                }
                else
                {
                    skipped.Add(new SkippedProcess(process, SkipReason.GameChain, member!.Role.ToString()));
                }

                continue;
            }

            if (background is null)
            {
                continue;
            }

            if (process.SessionId != sessionId && !profile.Background.IncludeServices)
            {
                skipped.Add(new SkippedProcess(process, SkipReason.OtherSession, $"session {process.SessionId}"));
                continue;
            }

            if (profile.Background.Scope == BackgroundScope.Listed
                && ProcessNamePattern.FirstMatch(profile.Background.Processes, process.Name) is null)
            {
                skipped.Add(new SkippedProcess(process, SkipReason.NotListed, null));
                continue;
            }

            backgroundActions.Add(new SetDefaultCpuSetsAction(process, PlanSide.Background, background.CpuSetIds));
            if (profile.Background.EcoQoS)
            {
                backgroundActions.Add(new SetEcoQoSAction(process));
            }

            if (profile.Background.Priority != BackgroundPriority.Unchanged)
            {
                backgroundActions.Add(new SetPriorityAction(process, profile.Background.Priority));
            }
        }

        return new PolicyPlan(
            profile,
            game,
            background,
            gameProcesses,
            chain,
            sessionId,
            [.. gameActions, .. backgroundActions],
            skipped,
            Warnings(topology, profile, game, gameProcesses, chain, steersGame));
    }

    private static bool IsKernel(ProcessInfo process) => process.Id is 0 or 4;

    private static List<string> Warnings(
        CpuTopology topology, Profile profile, CoreAssignment game, List<ProcessInfo> gameProcesses, GameChain chain, bool steersGame)
    {
        var warnings = new List<string>();
        if (gameProcesses.Count == 0)
        {
            warnings.Add($"The game is not running (no process named {string.Join(" or ", profile.Executables)}).");
        }

        if (profile.Chain.Enabled && gameProcesses.Count > 0 && chain.Launchers.Count == 0)
        {
            warnings.Add(
                "No known launcher started the game: the chain stops below the shell. Add the launcher to chain.launchers if it has one.");
        }

        if (steersGame)
        {
            // CPU Sets do not change what GetSystemInfo reports, so games keep sizing thread pools from the whole CPU.
            var poolGuess = topology.Cores.Count - 1;
            warnings.Add(
                $"The game gets {game.LogicalProcessorCount} logical processors on {game.PhysicalCoreCount} physical cores, " +
                $"but still sees {topology.LogicalProcessors.Count} logical processors and {topology.Cores.Count} cores. " +
                (poolGuess > game.LogicalProcessorCount
                    ? $"A game that sizes its pool as cores - 1 (CS2) starts {poolGuess} workers for {game.LogicalProcessorCount} threads (hypothesis H8)."
                    : "Check the game's own thread settings."));
        }

        return warnings;
    }
}
