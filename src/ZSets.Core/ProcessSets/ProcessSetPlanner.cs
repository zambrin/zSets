using ZSets.Core.Policies;
using ZSets.Core.Topology;

namespace ZSets.Core.ProcessSets;

/// <summary>What one rule does on this machine right now.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Cores">Its cores on this CPU; null when it does not fit.</param>
/// <param name="Problem">Why it does not fit or is not applied (disabled); null when it applies.</param>
/// <param name="Processes">Processes it owns now (the app and, with children, its descendants).</param>
public sealed record ProcessSetRuleResult(
    ProcessSetRule Rule,
    CoreAssignment? Cores,
    string? Problem,
    IReadOnlyList<ProcessInfo> Processes)
{
    /// <summary>True when the rule fits this CPU.</summary>
    public bool Fits => Cores is not null;
}

/// <summary>The result of <see cref="ProcessSetPlanner.Plan"/>.</summary>
/// <param name="Rules">One result per rule, in rule order.</param>
/// <param name="Actions">CPU Set actions, one per owned process (side <see cref="PlanSide.ProcessSet"/>).</param>
/// <param name="Skipped">Matched processes left alone, and why.</param>
public sealed record ProcessSetPlan(
    IReadOnlyList<ProcessSetRuleResult> Rules,
    IReadOnlyList<PolicyAction> Actions,
    IReadOnlyList<SkippedProcess> Skipped)
{
    /// <summary>An empty plan.</summary>
    public static ProcessSetPlan Empty { get; } = new([], [], []);

    /// <summary>IDs of the processes the rules own: a game session leaves them alone.</summary>
    public IReadOnlySet<int> Owned { get; } = Actions.Select(a => a.Process.Id).ToHashSet();
}

/// <summary>
/// The pure planner of Process Sets (ADR-0019): rules + topology + processes → which process gets which CPU Set.
/// </summary>
public static class ProcessSetPlanner
{
    /// <summary>Plans the rules.</summary>
    /// <param name="topology">CPU topology.</param>
    /// <param name="rules">Rules in priority order: the first enabled rule that matches a process owns it.</param>
    /// <param name="processes">Running processes.</param>
    /// <param name="gameExecutables">Executables of the enabled game profiles; such processes are never taken.</param>
    /// <returns>The plan.</returns>
    public static ProcessSetPlan Plan(
        CpuTopology topology,
        IReadOnlyList<ProcessSetRule> rules,
        IReadOnlyList<ProcessInfo> processes,
        IReadOnlyList<string> gameExecutables)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(gameExecutables);

        var taken = new HashSet<int>();
        var results = new List<ProcessSetRuleResult>();
        var actions = new List<PolicyAction>();
        var skipped = new List<SkippedProcess>();
        var children = ChildrenByParent(processes);

        foreach (var rule in rules)
        {
            var cores = TrySelect(topology, rule, out var problem);
            if (!rule.Enabled)
            {
                results.Add(new ProcessSetRuleResult(rule, cores, "disabled", []));
                continue;
            }

            if (cores is null)
            {
                results.Add(new ProcessSetRuleResult(rule, null, problem, []));
                continue;
            }

            var owned = new List<ProcessInfo>();
            foreach (var process in Members(rule, processes, children, gameExecutables))
            {
                if (!taken.Add(process.Id))
                {
                    continue; // an earlier rule owns it
                }

                if (NeverTouchList.Find(process.Name) is { } entry)
                {
                    skipped.Add(new SkippedProcess(process, SkipReason.NeverTouch, $"{entry.Category}: {entry.Pattern}"));
                    continue;
                }

                if (ProcessNamePattern.FirstMatch(gameExecutables, process.Name) is { } game)
                {
                    skipped.Add(new SkippedProcess(process, SkipReason.GameOfProfile, game));
                    continue;
                }

                owned.Add(process);
                actions.Add(new SetDefaultCpuSetsAction(process, PlanSide.ProcessSet, cores.CpuSetIds));
            }

            results.Add(new ProcessSetRuleResult(rule, cores, null, owned));
        }

        return new ProcessSetPlan(results, actions, skipped);
    }

    /// <summary>The cores of a target on a CPU.</summary>
    /// <param name="topology">CPU topology.</param>
    /// <param name="cores">The target.</param>
    /// <returns>The assignment.</returns>
    /// <exception cref="PolicyException">The target does not exist on this CPU.</exception>
    public static CoreAssignment Select(CpuTopology topology, ProcessSetCores cores)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(cores);
        switch (cores.Target)
        {
            case CoreTarget.Efficiency:
                var efficient = topology.CoresOf(CoreKind.Efficiency).ToList();
                if (!topology.IsHybrid || efficient.Count == 0)
                {
                    throw new PolicyException("This CPU has no efficiency cores.");
                }

                return new CoreAssignment(efficient, [.. efficient.SelectMany(c => c.LogicalProcessors).OrderBy(lp => lp.Ref)]);
            case CoreTarget.Performance:
                return CoreSelector.SelectGame(topology, new GameCores { PerformanceCores = true, Smt = SmtUse.AllThreads });
            default:
                return CoreSelector.SelectGame(topology, cores.Layout!);
        }
    }

    private static CoreAssignment? TrySelect(CpuTopology topology, ProcessSetRule rule, out string? problem)
    {
        try
        {
            problem = null;
            return Select(topology, rule.Cores);
        }
        catch (PolicyException ex)
        {
            problem = $"does not fit this CPU: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// The app's processes in user sessions, then (with children) every descendant, each once, roots first. The walk
    /// does not go below a game: its children belong to the game chain.
    /// </summary>
    private static IEnumerable<ProcessInfo> Members(
        ProcessSetRule rule, IReadOnlyList<ProcessInfo> processes, Dictionary<int, List<ProcessInfo>> children, IReadOnlyList<string> gameExecutables)
    {
        var roots = processes
            .Where(p => p.Id > 4 && p.SessionId != 0 && ProcessNamePattern.Matches(rule.App, p.Name))
            .OrderBy(p => p.Id)
            .ToList();
        var seen = new HashSet<int>();
        var queue = new Queue<ProcessInfo>(roots);
        while (queue.Count > 0)
        {
            var process = queue.Dequeue();
            if (!seen.Add(process.Id))
            {
                continue;
            }

            yield return process;
            if (!rule.Children
                || ProcessNamePattern.FirstMatch(gameExecutables, process.Name) is not null
                || !children.TryGetValue(process.Id, out var kids))
            {
                continue;
            }

            foreach (var kid in kids.Where(k => k.SessionId != 0 && GameChain.IsParentOf(process, k)))
            {
                queue.Enqueue(kid);
            }
        }
    }

    private static Dictionary<int, List<ProcessInfo>> ChildrenByParent(IReadOnlyList<ProcessInfo> processes) =>
        processes
            .Where(p => p.Id > 4)
            .GroupBy(p => p.ParentId)
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id).ToList());
}
