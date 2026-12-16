using System.Globalization;
using System.Text;
using ZSets.Core.Policies;

namespace ZSets.Core.Applying;

/// <summary>Formats applier, restorer and journal results for <c>zsets apply</c>, <c>restore</c> and <c>status</c>.</summary>
public static class ApplyReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Formats the outcomes of one apply pass, one line per process.</summary>
    /// <param name="outcomes">Outcomes.</param>
    /// <returns>Multi-line text; empty when there is nothing to report.</returns>
    public static string FormatApply(IReadOnlyList<ActionOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var sb = new StringBuilder();
        foreach (var group in outcomes.GroupBy(o => o.Action.Process))
        {
            var parts = group.Select(o => $"{PlanReport.Describe(o.Action)}: {Status(o.Status, o.ErrorCode)}");
            sb.AppendLine(Inv, $"  {group.Key.Name,-32} {group.Key.Id,7}  {string.Join(" · ", parts)}");
        }

        return sb.ToString();
    }

    /// <summary>Counts outcomes by status: <c>12 applied, 3 already set, 2 access denied</c>.</summary>
    /// <param name="outcomes">Outcomes.</param>
    /// <returns>One line.</returns>
    public static string Summary(IEnumerable<ActionOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var counts = outcomes.GroupBy(o => o.Status).OrderBy(g => g.Key).Select(g => string.Create(Inv, $"{g.Count()} {Status(g.Key, 0)}"));
        var text = string.Join(", ", counts);
        return text.Length == 0 ? "nothing to do" : text;
    }

    /// <summary>Formats restore outcomes, one line per entry.</summary>
    /// <param name="outcomes">Outcomes.</param>
    /// <returns>Multi-line text.</returns>
    public static string FormatRestore(IReadOnlyList<RestoreOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var sb = new StringBuilder();
        foreach (var o in outcomes)
        {
            sb.AppendLine(Inv, $"  {Describe(o.Entry)}: {Status(o.Status, o.ErrorCode)}");
        }

        var counts = outcomes.GroupBy(o => o.Status).OrderBy(g => g.Key).Select(g => string.Create(Inv, $"{g.Count()} {Status(g.Key, 0)}"));
        sb.AppendLine(Inv, $"Restore: {(outcomes.Count == 0 ? "nothing to undo" : string.Join(", ", counts))}");
        return sb.ToString();
    }

    /// <summary>Formats an open journal for <c>zsets status</c>.</summary>
    /// <param name="journal">The journal.</param>
    /// <returns>Multi-line text.</returns>
    public static string FormatJournal(JournalSession journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var sb = new StringBuilder();
        sb.AppendLine(Inv, $"Profile {journal.Profile} applied since {journal.StartedAtUtc:yyyy-MM-dd HH:mm:ss} UTC · {journal.Entries.Count} change(s) to undo");
        foreach (var entry in journal.Entries)
        {
            sb.AppendLine(Inv, $"  {Describe(entry)}");
        }

        return sb.ToString();
    }

    /// <summary>Describes a journal entry in one line.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Text.</returns>
    public static string Describe(JournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var who = entry is ProcessJournalEntry p ? string.Create(Inv, $"{p.ProcessName,-32} {p.ProcessId,7}  ") : string.Empty;
        return who + entry switch
        {
            CpuSetsEntry e => $"CPU Set {Ids(e.Previous)} → {Ids(e.Applied)}",
            EcoQoSEntry e => $"EcoQoS {Throttling(e.Previous)} → {Throttling(e.Applied)}",
            PriorityEntry e => $"priority {e.Previous} → {e.Applied}{(e.Inherited ? " (inherited)" : "")}",
            PowerPlanEntry e => $"power plan {e.PreviousSchemeName} ({e.PreviousScheme}) → {e.SessionSchemeName} ({e.SessionScheme})",
            _ => entry.GetType().Name,
        };
    }

    private static string Ids(IReadOnlyList<uint> ids) =>
        ids.Count == 0 ? "none" : string.Create(Inv, $"{ids.Count} ({PlanReport.Ranges(ids.Select(i => (int)i), hex: true)})");

    private static string Throttling(PowerThrottlingState s) =>
        s.ControlMask == 0 ? "auto" : s.EcoQoS ? "on" : string.Create(Inv, $"control 0x{s.ControlMask:X} state 0x{s.StateMask:X}");

    private static string Status(ActionStatus status, int error) => status switch
    {
        ActionStatus.Applied => "applied",
        ActionStatus.AlreadySet => "already set",
        ActionStatus.AccessDenied => "access denied",
        ActionStatus.ProcessExited => "process exited",
        ActionStatus.Failed => error == 0 ? "failed" : string.Create(Inv, $"failed (error {error})"),
        _ => status.ToString(),
    };

    private static string Status(RestoreStatus status, int error) => status switch
    {
        RestoreStatus.Restored => "restored",
        RestoreStatus.ProcessExited => "process exited",
        RestoreStatus.ChangedByOthers => "changed by something else, left alone",
        RestoreStatus.AccessDenied => "access denied, kept in journal",
        RestoreStatus.Failed => error == 0 ? "failed, kept in journal" : string.Create(Inv, $"failed (error {error}), kept in journal"),
        _ => status.ToString(),
    };
}
