using ZSets.Core.Policies;

namespace ZSets.Core.Applying;

/// <summary>What happened to one planned action.</summary>
public enum ActionStatus
{
    /// <summary>The change was made and recorded in the journal.</summary>
    Applied,
    /// <summary>The process was already in the wanted state (or lower, for priority); nothing was changed or recorded.</summary>
    AlreadySet,
    /// <summary>Windows denied access; the process was skipped (ADR-0005: no privilege is raised to get around it).</summary>
    AccessDenied,
    /// <summary>The process exited before the change.</summary>
    ProcessExited,
    /// <summary>Another Windows error; nothing was changed.</summary>
    Failed,
}

/// <summary>The result of one planned action.</summary>
/// <param name="Action">The action.</param>
/// <param name="Status">What happened.</param>
/// <param name="ErrorCode">Win32 error code, when there is one.</param>
public sealed record ActionOutcome(PolicyAction Action, ActionStatus Status, int ErrorCode = 0);

/// <summary>
/// Carries out a <see cref="PolicyPlan"/> on the system through <see cref="IProcessControl"/>, writing each change to
/// the undo journal before making it.
/// </summary>
/// <remarks>
/// <para>For each action: read the current value, record it in the journal (saved to disk), then make the change; if
/// the change fails, the entry is removed again. A crash at any point leaves a journal that <see cref="Restorer"/> can
/// replay: putting back a value that was never changed is harmless.</para>
/// <para>An applier remembers the processes it has handled, so the same plan can be applied again and again (watch
/// mode) and only new processes are opened. A process that denied access is not retried.</para>
/// </remarks>
/// <param name="control">Windows calls.</param>
/// <param name="journal">The open journal.</param>
/// <param name="time">Clock for journal timestamps.</param>
public sealed class Applier(IProcessControl control, JournalSession journal, TimeProvider time)
{
    private readonly HashSet<int> _handled = [];

    /// <summary>Applies the actions of a plan to processes not handled yet.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="running">Every running process ID; handled processes that are gone are forgotten.</param>
    /// <returns>The outcome of every action that was tried in this call, in plan order.</returns>
    public IReadOnlyList<ActionOutcome> Apply(PolicyPlan plan, IEnumerable<int> running)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(running);
        _handled.IntersectWith(running);

        var outcomes = new List<ActionOutcome>();
        foreach (var group in plan.Actions.GroupBy(a => a.Process.Id))
        {
            if (!_handled.Add(group.Key))
            {
                continue;
            }

            var identity = control.Identify(group.Key);
            if (!identity.IsOk)
            {
                outcomes.AddRange(group.Select(a => new ActionOutcome(a, ToActionStatus(identity.Status), identity.ErrorCode)));
                continue;
            }

            var stop = false;
            foreach (var action in group)
            {
                if (stop)
                {
                    // The process is gone or shut us out: the rest of its actions would fail the same way.
                    outcomes.Add(new ActionOutcome(action, outcomes[^1].Status, outcomes[^1].ErrorCode));
                    continue;
                }

                var outcome = ApplyOne(identity.Value, action);
                outcomes.Add(outcome);
                stop = outcome.Status == ActionStatus.ProcessExited
                    || (outcome.Status == ActionStatus.AccessDenied && action is SetDefaultCpuSetsAction);
            }
        }

        return outcomes;
    }

    private ActionOutcome ApplyOne(ProcessKey key, PolicyAction action) => action switch
    {
        SetDefaultCpuSetsAction a => ApplyCpuSets(key, a),
        SetEcoQoSAction a => ApplyEcoQoS(key, a),
        SetPriorityAction a => ApplyPriority(key, a),
        _ => throw new InvalidOperationException($"Unknown action {action.GetType().Name}."),
    };

    private ActionOutcome ApplyCpuSets(ProcessKey key, SetDefaultCpuSetsAction action)
    {
        var previous = control.GetDefaultCpuSets(key);
        if (!previous.IsOk)
        {
            return Fail(action, previous.WithoutValue);
        }

        if (SameSet(previous.Value!, action.CpuSetIds))
        {
            return new ActionOutcome(action, ActionStatus.AlreadySet);
        }

        var entry = new CpuSetsEntry
        {
            RecordedAtUtc = time.GetUtcNow(),
            ProcessId = key.ProcessId,
            CreationTime = key.CreationTime,
            ProcessName = action.Process.Name,
            Side = action.Side,
            Previous = [.. previous.Value!],
            Applied = [.. action.CpuSetIds],
        };
        return Change(action, entry, () => control.SetDefaultCpuSets(key, action.CpuSetIds));
    }

    private ActionOutcome ApplyEcoQoS(ProcessKey key, SetEcoQoSAction action)
    {
        var previous = control.GetPowerThrottling(key);
        if (!previous.IsOk)
        {
            return Fail(action, previous.WithoutValue);
        }

        var wanted = previous.Value.WithEcoQoS();
        if (wanted == previous.Value)
        {
            return new ActionOutcome(action, ActionStatus.AlreadySet);
        }

        var entry = new EcoQoSEntry
        {
            RecordedAtUtc = time.GetUtcNow(),
            ProcessId = key.ProcessId,
            CreationTime = key.CreationTime,
            ProcessName = action.Process.Name,
            Side = PlanSide.Background,
            Previous = previous.Value,
            Applied = wanted,
        };
        return Change(action, entry, () => control.SetPowerThrottling(key, wanted));
    }

    private ActionOutcome ApplyPriority(ProcessKey key, SetPriorityAction action)
    {
        var wanted = action.Priority switch
        {
            BackgroundPriority.BelowNormal => PriorityClass.BelowNormal,
            BackgroundPriority.Idle => PriorityClass.Idle,
            _ => throw new InvalidOperationException($"Priority action with {action.Priority}."),
        };

        var previous = control.GetPriorityClass(key);
        if (!previous.IsOk)
        {
            return Fail(action, previous.WithoutValue);
        }

        // Only ever lower a priority: a process already at or below the target is left as it is.
        if (previous.Value.Rank() <= wanted.Rank())
        {
            return new ActionOutcome(action, ActionStatus.AlreadySet);
        }

        var entry = new PriorityEntry
        {
            RecordedAtUtc = time.GetUtcNow(),
            ProcessId = key.ProcessId,
            CreationTime = key.CreationTime,
            ProcessName = action.Process.Name,
            Side = PlanSide.Background,
            Previous = previous.Value,
            Applied = wanted,
        };
        return Change(action, entry, () => control.SetPriorityClass(key, wanted));
    }

    private ActionOutcome Change(PolicyAction action, JournalEntry entry, Func<ControlResult> change)
    {
        journal.Add(entry);
        var result = change();
        if (result.IsOk)
        {
            return new ActionOutcome(action, ActionStatus.Applied);
        }

        journal.Remove(entry);
        return Fail(action, result);
    }

    private static ActionOutcome Fail(PolicyAction action, ControlResult result) =>
        new(action, ToActionStatus(result.Status), result.ErrorCode);

    private static ActionStatus ToActionStatus(ControlStatus status) => status switch
    {
        ControlStatus.AccessDenied => ActionStatus.AccessDenied,
        ControlStatus.Gone => ActionStatus.ProcessExited,
        _ => ActionStatus.Failed,
    };

    internal static bool SameSet(IReadOnlyList<uint> a, IReadOnlyList<uint> b) =>
        a.Count == b.Count && a.Order().SequenceEqual(b.Order());
}
