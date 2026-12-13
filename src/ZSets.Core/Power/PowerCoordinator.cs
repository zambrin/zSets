using System.Globalization;
using ZSets.Core.Applying;

namespace ZSets.Core.Power;

/// <summary>Something that wants a zSets power plan now: a running game session or a running app whose rule names a plan.</summary>
/// <param name="Owner">Who, for reports: <c>game cs2-game-power</c>, <c>app obs64</c>.</param>
/// <param name="Plan">The plan.</param>
public sealed record PowerRequest(string Owner, PowerPlan Plan);

/// <summary>One setting of the merged plan and the request it came from.</summary>
/// <param name="Id">The setting.</param>
/// <param name="Value">Its value.</param>
/// <param name="Owner">The request that won it.</param>
public sealed record MergedPowerSetting(PowerSettingId Id, uint Value, string Owner);

/// <summary>The settings every request wants together.</summary>
/// <param name="Owners">Owners in priority order.</param>
/// <param name="Settings">One value per setting.</param>
/// <param name="Conflicts">Settings two requests want differently, with the winner, for the report.</param>
public sealed record MergedPower(IReadOnlyList<string> Owners, IReadOnlyList<MergedPowerSetting> Settings, IReadOnlyList<string> Conflicts)
{
    /// <summary>Nothing wants a plan.</summary>
    public static MergedPower None { get; } = new([], [], []);
}

/// <summary>Merges power plan requests (ADR-0020).</summary>
public static class PowerPlanMerge
{
    /// <summary>
    /// Merges requests given in priority order (Process Sets rules in list order, then the game): for each setting the
    /// first request that names it wins.
    /// </summary>
    /// <param name="requests">The requests, highest priority first.</param>
    /// <returns>The merged settings.</returns>
    public static MergedPower Merge(IReadOnlyList<PowerRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var settings = new List<MergedPowerSetting>();
        var conflicts = new List<string>();
        foreach (var request in requests)
        {
            foreach (var (id, value) in request.Plan.Resolve())
            {
                var winner = settings.FirstOrDefault(s => s.Id == id);
                if (winner is null)
                {
                    settings.Add(new MergedPowerSetting(id, value, request.Owner));
                }
                else if (winner.Value != value)
                {
                    conflicts.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{PowerSettings.Name(id)}: {winner.Owner} wants {winner.Value}, {request.Owner} wants {value}; {winner.Value} wins"));
                }
            }
        }

        return new MergedPower([.. requests.Select(r => r.Owner)], settings, conflicts);
    }
}

/// <summary>
/// Owns the one zSets session power plan the service runs for every game and app that wants a plan (ADR-0020): a copy of
/// the user's active plan, created when the first request appears, rewritten in place when the requests change, and
/// removed (the user's plan back) when none is left. The user's own plans are only read and reactivated.
/// </summary>
/// <remarks>
/// Write-ahead like <see cref="PowerSession"/>: the copy's GUID and the user's plan are recorded in a
/// <see cref="PowerPlanEntry"/> in its own journal before the copy is created, so <see cref="Recover"/> undoes a crash.
/// </remarks>
public sealed class PowerCoordinator
{
    /// <summary>Profile name written in the journal header.</summary>
    public const string JournalName = "power";

    private readonly IPowerControl _power;
    private readonly IJournalStore _store;
    private readonly TimeProvider _time;
    private readonly int _ownerProcessId;
    private JournalSession? _journal;
    private MergedPower _applied = MergedPower.None;
    private string? _failedFor;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="power">Windows power calls.</param>
    /// <param name="store">Where its journal lives.</param>
    /// <param name="time">Clock for journal timestamps.</param>
    /// <param name="ownerProcessId">Process that owns the journal.</param>
    public PowerCoordinator(IPowerControl power, IJournalStore store, TimeProvider time, int ownerProcessId)
    {
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        _power = power;
        _store = store;
        _time = time;
        _ownerProcessId = ownerProcessId;
    }

    /// <summary>The recorded session plan, when one exists.</summary>
    public PowerPlanEntry? Current => _journal?.Entries.OfType<PowerPlanEntry>().LastOrDefault();

    /// <summary>What the session plan holds now (empty when there is none).</summary>
    public MergedPower Applied => _applied;

    /// <summary>The last failure, until the requests change.</summary>
    public string? Problem { get; private set; }

    /// <summary>Undoes a power journal left by an earlier run. Call it once at start.</summary>
    /// <returns>Log lines.</returns>
    public IReadOnlyList<string> Recover()
    {
        if (_journal is not null)
        {
            throw new InvalidOperationException("Recover runs before anything is applied.");
        }

        if (JournalSession.Open(_store) is not { } leftover)
        {
            return [];
        }

        _journal = leftover;
        var lines = Undo("left by an earlier run");
        if (Current is not null)
        {
            // Keep the journal for the next try, but do not treat it as our live copy.
            _journal = null;
        }

        return lines;
    }

    /// <summary>
    /// Makes the session plan hold what the requests want: created on the first request, rewritten when they change,
    /// removed when there are none.
    /// </summary>
    /// <param name="requests">The requests, highest priority first.</param>
    /// <returns>Log lines; empty when nothing changed.</returns>
    public IReadOnlyList<string> Update(IReadOnlyList<PowerRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            _failedFor = null;
            Problem = null;
            return Current is null ? [] : Undo("no game or app wants a zSets power plan now");
        }

        var merged = PowerPlanMerge.Merge(requests);
        var key = Key(merged);
        if (Current is not null && Key(_applied) == key)
        {
            _applied = merged;
            return [];
        }

        if (_failedFor == key)
        {
            return [];
        }

        var lines = Current is null ? Create(merged) : Rewrite(merged);
        if (Problem is null)
        {
            _failedFor = null;
            _applied = merged;
            lines.AddRange(merged.Conflicts.Select(c => "power plan conflict: " + c));
        }
        else
        {
            _failedFor = key;
        }

        return lines;
    }

    /// <summary>Puts the user's plan back and deletes the session plan (pause, stop).</summary>
    /// <param name="reason">Why, for the log.</param>
    /// <returns>Log lines.</returns>
    public IReadOnlyList<string> Stop(string reason)
    {
        _failedFor = null;
        Problem = null;
        return Current is null ? [] : Undo(reason);
    }

    private List<string> Create(MergedPower merged)
    {
        Problem = null;
        var active = _power.GetActiveScheme();
        if (!active.IsOk)
        {
            return Fail($"cannot read the active plan ({Error(active.WithoutValue)})");
        }

        var previousName = _power.GetSchemeName(active.Value) is { IsOk: true } n ? n.Value! : "unnamed plan";
        var entry = new PowerPlanEntry
        {
            RecordedAtUtc = _time.GetUtcNow(),
            PreviousScheme = active.Value,
            PreviousSchemeName = previousName,
            SessionScheme = Guid.NewGuid(),
            SessionSchemeName = $"{PowerSession.SchemeNamePrefix} ({string.Join(", ", merged.Owners)})",
        };
        _journal = JournalSession.Start(_store, JournalName, _ownerProcessId, _time);
        _journal.Add(entry);

        var problem = Step(_power.DuplicateScheme(entry.PreviousScheme, entry.SessionScheme), "cannot copy the active plan")
            ?? Step(_power.SetSchemeName(entry.SessionScheme, entry.SessionSchemeName), "cannot name the session plan")
            ?? Write(entry, merged, MergedPower.None)
            ?? Step(_power.SetActiveScheme(entry.SessionScheme), "cannot activate the session plan");
        if (problem is null)
        {
            return [$"power plan: {entry.SessionSchemeName} active (copy of {previousName}; {Describe(merged)})"];
        }

        var undo = PowerRestore.Undo(_power, entry);
        if (undo.Settled)
        {
            _journal.Remove(entry);
            _journal.Close();
            _journal = null;
        }

        return Fail(problem + (undo.Settled ? string.Empty : "; cleanup failed, it stays in the power journal"));
    }

    private List<string> Rewrite(MergedPower merged)
    {
        Problem = null;
        var entry = Current!;
        var problem = Write(entry, merged, _applied);
        if (problem is not null)
        {
            return Fail(problem);
        }

        // Changed values of the active plan take effect when it is activated again; a plan the user switched to is kept.
        var active = _power.GetActiveScheme();
        if (active.IsOk && active.Value == entry.SessionScheme
            && Step(_power.SetActiveScheme(entry.SessionScheme), "cannot reapply the session plan") is { } failed)
        {
            return Fail(failed);
        }

        return [$"power plan: {entry.SessionSchemeName} now {Describe(merged)} (for {string.Join(", ", merged.Owners)})"];
    }

    /// <summary>Writes the wanted values; settings only the old set had get the user's plan's value back.</summary>
    private string? Write(PowerPlanEntry entry, MergedPower wanted, MergedPower before)
    {
        var targets = wanted.Settings.Select(s => (s.Id, Value: (uint?)s.Value)).ToList();
        targets.AddRange(before.Settings.Where(b => wanted.Settings.All(w => w.Id != b.Id)).Select(b => (b.Id, Value: (uint?)null)));
        foreach (var (id, value) in targets)
        {
            foreach (var source in (PowerSource[])[PowerSource.AC, PowerSource.DC])
            {
                var target = value;
                if (target is null)
                {
                    var original = _power.ReadValue(entry.PreviousScheme, id, source);
                    if (!original.IsOk)
                    {
                        // The user's plan is gone or unreadable: leave the copy's value, it goes with the copy.
                        continue;
                    }

                    target = original.Value;
                }

                // Read first: writing a setting this Windows does not have would silently create a dead value.
                var current = _power.ReadValue(entry.SessionScheme, id, source);
                if (!current.IsOk)
                {
                    return current.Status == ControlStatus.Gone
                        ? $"setting {PowerSettings.Name(id)} does not exist on this machine"
                        : $"cannot read {PowerSettings.Name(id)} ({Error(current.WithoutValue)})";
                }

                if (current.Value != target && _power.WriteValue(entry.SessionScheme, id, source, target.Value) is { IsOk: false } write)
                {
                    return $"cannot write {PowerSettings.Name(id)} {source} ({Error(write)})";
                }
            }
        }

        return null;
    }

    private List<string> Undo(string reason)
    {
        var entry = Current!;
        var outcome = PowerRestore.Undo(_power, entry);
        if (!outcome.Settled)
        {
            return [$"power plan: could not restore ({outcome.Status}, error {outcome.ErrorCode}); kept in the power journal for the next try"];
        }

        _journal!.Remove(entry);
        _journal.Close();
        _journal = null;
        _applied = MergedPower.None;
        var back = outcome.Status == RestoreStatus.ChangedByOthers ? "the plan you switched to stays" : $"back to {entry.PreviousSchemeName}";
        return [$"power plan: {reason}; {back}, {entry.SessionSchemeName} deleted"];
    }

    private List<string> Fail(string message)
    {
        Problem = message;
        return [$"power plan not changed: {message}"];
    }

    private static string? Step(ControlResult result, string what) => result.IsOk ? null : $"{what} ({Error(result)})";

    private static string Key(MergedPower merged) =>
        string.Join(';', merged.Settings.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Id}={s.Value}")));

    private static string Describe(MergedPower merged) =>
        string.Join(", ", merged.Settings.Select(s => string.Create(CultureInfo.InvariantCulture, $"{PowerSettings.Name(s.Id)}={s.Value}")));

    private static string Error(ControlResult result) => result.Status switch
    {
        ControlStatus.AccessDenied => "access denied",
        _ => $"{result.Status}, error {result.ErrorCode}",
    };
}
