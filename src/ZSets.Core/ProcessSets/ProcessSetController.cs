using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.Core.ProcessSets;

/// <summary>
/// Keeps the Process Sets rules applied (ADR-0019), with no Windows call in it: the service feeds it process
/// snapshots. It has its own journal, so the end of a game session never undoes a rule, and a rule always wins over a
/// game session: the service plans the rules first and gives their processes to the game session as leave-alone.
/// </summary>
/// <remarks>Not thread-safe: the service calls it from one loop.</remarks>
public sealed class ProcessSetController
{
    /// <summary>Name written into the journal's profile field.</summary>
    public const string JournalName = "process-sets";

    private readonly CpuTopology _topology;
    private readonly IProcessControl _control;
    private readonly IJournalStore _store;
    private readonly TimeProvider _time;
    private readonly int _ownerProcessId;
    private IReadOnlyList<ProcessSetRule> _rules = [];
    private JournalSession? _journal;
    private Applier? _applier;
    private bool _paused;

    /// <summary>Creates the controller.</summary>
    /// <param name="topology">This machine's CPU.</param>
    /// <param name="control">Windows calls.</param>
    /// <param name="store">Where the Process Sets journal lives (not the game session's).</param>
    /// <param name="time">Clock.</param>
    /// <param name="ownerProcessId">ID of the service process, written into the journal.</param>
    public ProcessSetController(CpuTopology topology, IProcessControl control, IJournalStore store, TimeProvider time, int ownerProcessId)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        _topology = topology;
        _control = control;
        _store = store;
        _time = time;
        _ownerProcessId = ownerProcessId;
    }

    /// <summary>The rules, in priority order.</summary>
    public IReadOnlyList<ProcessSetRule> Rules => _rules;

    /// <summary>The last plan applied (empty while paused).</summary>
    public ProcessSetPlan LastPlan { get; private set; } = ProcessSetPlan.Empty;

    /// <summary>True while paused.</summary>
    public bool Paused => _paused;

    /// <summary>Number of changes recorded in the Process Sets journal right now.</summary>
    public int JournalEntries => _journal?.Entries.Count ?? 0;

    /// <summary>Undoes a Process Sets journal left by an earlier run. Call it once at start.</summary>
    /// <returns>The outcomes, or null when there was no journal.</returns>
    public IReadOnlyList<RestoreOutcome>? Recover()
    {
        if (_journal is not null)
        {
            throw new InvalidOperationException("Recover runs before anything is applied.");
        }

        var leftover = JournalSession.Open(_store);
        return leftover is null ? null : Restorer.Restore(_control, leftover);
    }

    /// <summary>
    /// Checks and stores the rules. Everything applied so far is restored first, so the next <see cref="Apply"/> puts
    /// each process on the cores of the new rules (a changed rule, a removed one, a new order).
    /// </summary>
    /// <param name="rules">Rules in priority order.</param>
    /// <returns>What restoring did.</returns>
    /// <exception cref="PolicyException">A rule is invalid or listed twice; nothing changes.</exception>
    public WatchUpdate SetRules(IReadOnlyList<ProcessSetRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var rule in rules)
        {
            ProcessSetRule.Validate(rule);
        }

        var duplicate = rules.GroupBy(r => ProcessNamePattern.Normalize(r.App)).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new PolicyException($"There are two Process Sets rules for {duplicate.First().App}.");
        }

        _rules = [.. rules];
        return RestoreAll("rules changed");
    }

    /// <summary>Plans the rules against a snapshot. Pure: changes nothing.</summary>
    /// <param name="processes">Every running process.</param>
    /// <param name="gameExecutables">Executables of the enabled game profiles, never taken by a rule.</param>
    /// <returns>The plan; empty while paused.</returns>
    public ProcessSetPlan Plan(IReadOnlyList<ProcessInfo> processes, IReadOnlyList<string> gameExecutables) =>
        _paused ? ProcessSetPlan.Empty : ProcessSetPlanner.Plan(_topology, _rules, processes, gameExecutables);

    /// <summary>
    /// Applies a plan: forgets entries of processes that are gone, releases processes no rule owns any more, and sets
    /// the CPU Set of new ones.
    /// </summary>
    /// <param name="plan">A plan from <see cref="Plan"/> for the same snapshot.</param>
    /// <param name="processes">The snapshot.</param>
    /// <returns>What it did.</returns>
    public WatchUpdate Apply(ProcessSetPlan plan, IReadOnlyList<ProcessInfo> processes)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(processes);
        LastPlan = plan;
        if (_paused || (plan.Actions.Count == 0 && _journal is null))
        {
            return WatchUpdate.None;
        }

        _journal ??= JournalSession.Open(_store) ?? JournalSession.Start(_store, JournalName, _ownerProcessId, _time);
        _applier ??= new Applier(_control, _journal, _time);

        var running = processes.Select(p => p.Id).ToList();
        var alive = running.ToHashSet();
        // Rules live for weeks: entries of exited processes would pile up, and nothing is left to undo for them.
        _journal.RemoveAll(_journal.Entries.OfType<ProcessJournalEntry>().Where(e => !alive.Contains(e.ProcessId)));
        var released = _applier.Release(plan.Actions, running);
        var applied = _applier.Apply(plan.Actions, running);
        if (_journal.Entries.Count == 0)
        {
            _journal.Close();
        }

        return new WatchUpdate(null, applied, released, null, [], []);
    }

    /// <summary>Restores everything and applies nothing until <see cref="Resume"/>.</summary>
    /// <returns>What restoring did.</returns>
    public WatchUpdate Pause()
    {
        _paused = true;
        LastPlan = ProcessSetPlan.Empty;
        return RestoreAll("paused");
    }

    /// <summary>Applies again from the next pass.</summary>
    public void Resume() => _paused = false;

    /// <summary>Restores everything (the service is stopping).</summary>
    /// <param name="reason">Why, for the log.</param>
    /// <returns>What it did.</returns>
    public WatchUpdate Stop(string reason) => RestoreAll(reason);

    private WatchUpdate RestoreAll(string reason)
    {
        var journal = _journal ?? JournalSession.Open(_store);
        _journal = null;
        _applier = null;
        if (journal is null)
        {
            return WatchUpdate.None;
        }

        var restored = Restorer.Restore(_control, journal);
        var notes = new List<string> { $"Process Sets: {reason}" };
        if (journal.Entries.Count > 0)
        {
            notes.Add($"Process Sets: {journal.Entries.Count} change(s) could not be undone; they stay in the journal for the next try");
            // Keep them: the next Apply opens this journal again and a later restore retries them.
        }

        return new WatchUpdate(null, [], [], null, restored, notes);
    }
}
