using ZSets.Core.Power;

namespace ZSets.Core.Applying;

/// <summary>What happened to one journal entry on restore.</summary>
public enum RestoreStatus
{
    /// <summary>The previous value was put back.</summary>
    Restored,
    /// <summary>The process exited: its changes went with it.</summary>
    ProcessExited,
    /// <summary>Something else changed the value after zSets; it was left alone.</summary>
    ChangedByOthers,
    /// <summary>Windows denied access; the entry stays in the journal.</summary>
    AccessDenied,
    /// <summary>Another Windows error; the entry stays in the journal.</summary>
    Failed,
}

/// <summary>The result of restoring one journal entry.</summary>
/// <param name="Entry">The entry.</param>
/// <param name="Status">What happened.</param>
/// <param name="ErrorCode">Win32 error code, when there is one.</param>
public sealed record RestoreOutcome(JournalEntry Entry, RestoreStatus Status, int ErrorCode = 0)
{
    /// <summary>True when the entry is settled and leaves the journal.</summary>
    public bool Settled => Status is RestoreStatus.Restored or RestoreStatus.ProcessExited or RestoreStatus.ChangedByOthers;
}

/// <summary>
/// Undoes a journal: newest change first, each one only if the process is still the same one and still holds the value
/// zSets set. Entries that could not be undone stay in the journal so a later <c>zsets restore</c> can retry them.
/// </summary>
public static class Restorer
{
    /// <summary>Restores every entry of the journal.</summary>
    /// <param name="control">Windows calls.</param>
    /// <param name="journal">The open journal. It is deleted when every entry is settled.</param>
    /// <param name="power">Power plan calls; without them a <see cref="PowerPlanEntry"/> fails and stays in the journal.</param>
    /// <returns>One outcome per entry, newest first.</returns>
    public static IReadOnlyList<RestoreOutcome> Restore(IProcessControl control, JournalSession journal, IPowerControl? power = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(journal);

        var outcomes = journal.Entries.Reverse().Select(entry => RestoreOne(control, entry, power)).ToList();
        journal.RemoveAll(outcomes.Where(o => o.Settled).Select(o => o.Entry));
        journal.Close();
        return outcomes;
    }

    internal static RestoreOutcome RestoreOne(IProcessControl control, JournalEntry entry, IPowerControl? power = null) => entry switch
    {
        PowerPlanEntry e => power is null ? new RestoreOutcome(e, RestoreStatus.Failed) : PowerRestore.Undo(power, e),
        CpuSetsEntry e => Undo(
            e,
            control.GetDefaultCpuSets(e.Key),
            current => Applier.SameSet(current, e.Applied),
            () => control.SetDefaultCpuSets(e.Key, e.Previous)),
        EcoQoSEntry e => Undo(
            e,
            control.GetPowerThrottling(e.Key),
            current => current == e.Applied,
            () => control.SetPowerThrottling(e.Key, e.Previous)),
        PriorityEntry e => Undo(
            e,
            control.GetPriorityClass(e.Key),
            current => current == e.Applied,
            () => control.SetPriorityClass(e.Key, e.Previous)),
        _ => throw new InvalidOperationException($"Unknown journal entry {entry.GetType().Name}."),
    };

    private static RestoreOutcome Undo<T>(JournalEntry entry, ControlResult<T> current, Func<T, bool> stillOurs, Func<ControlResult> putBack)
    {
        if (!current.IsOk)
        {
            return Outcome(entry, current.WithoutValue);
        }

        if (!stillOurs(current.Value!))
        {
            return new RestoreOutcome(entry, RestoreStatus.ChangedByOthers);
        }

        var result = putBack();
        return result.IsOk ? new RestoreOutcome(entry, RestoreStatus.Restored) : Outcome(entry, result);
    }

    private static RestoreOutcome Outcome(JournalEntry entry, ControlResult result) => new(
        entry,
        result.Status switch
        {
            ControlStatus.Gone => RestoreStatus.ProcessExited,
            ControlStatus.AccessDenied => RestoreStatus.AccessDenied,
            _ => RestoreStatus.Failed,
        },
        result.ErrorCode);
}
