using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Power;

/// <summary>What <see cref="PowerSession.Update"/> did.</summary>
public enum PowerChange
{
    /// <summary>Nothing: the profile coexists with Windows, or the session plan is already in the wanted state.</summary>
    None,
    /// <summary>The session plan was created and activated.</summary>
    Activated,
    /// <summary>The previous plan was reactivated and the session plan deleted.</summary>
    Deactivated,
    /// <summary>Activating failed; whatever was done was undone (see the message).</summary>
    ActivateFailed,
    /// <summary>Deactivating failed; the entry stays in the journal for <c>zsets restore</c>.</summary>
    DeactivateFailed,
}

/// <summary>The result of one <see cref="PowerSession.Update"/>.</summary>
/// <param name="Change">What happened.</param>
/// <param name="Message">A line for the user, empty for <see cref="PowerChange.None"/>.</param>
public sealed record PowerOutcome(PowerChange Change, string Message)
{
    /// <summary>Nothing happened.</summary>
    public static PowerOutcome Nothing { get; } = new(PowerChange.None, string.Empty);
}

/// <summary>
/// Runs a profile's power plan for one game session (ADR-0006, ADR-0015): while the game runs, a copy of the user's active
/// plan with the profile's settings is active; when the game exits, the user's plan comes back and the copy is deleted.
/// The user's own plans are only ever read and reactivated, never written.
/// </summary>
/// <remarks>
/// Write-ahead like the <see cref="Applier"/>: the GUID of the new plan is chosen first and recorded with the previous
/// plan in a <see cref="PowerPlanEntry"/> before the plan is created, so a crash at any step leaves a journal that
/// <see cref="PowerRestore"/> can undo. Hosts (the CLI hold loop, the service) call <see cref="Update"/> each time they
/// re-plan.
/// </remarks>
/// <param name="power">Windows power calls.</param>
/// <param name="journal">The open journal.</param>
/// <param name="profile">The profile; only its <see cref="Profile.Power"/> section is used.</param>
/// <param name="time">Clock for journal timestamps.</param>
/// <param name="plans">Where the profile's <see cref="PowerRules.Plan"/> is looked up; shipped plans only when null.</param>
public sealed class PowerSession(IPowerControl power, JournalSession journal, Profile profile, TimeProvider time, PowerPlanCatalog? plans = null)
{
    /// <summary>Name prefix of the plans zSets creates.</summary>
    public const string SchemeNamePrefix = "zSets session";

    private bool _failed;

    /// <summary>True when the profile asks for a session plan.</summary>
    public bool Enabled => profile.Power.Mode == PowerMode.Session;

    /// <summary>The recorded session plan, when one is active.</summary>
    public PowerPlanEntry? Current => journal.Entries.OfType<PowerPlanEntry>().LastOrDefault();

    /// <summary>
    /// Activates the session plan when the game runs and deactivates it when the game is gone. A failed activation is
    /// not retried until the game exits, so a denied call is not repeated every pass.
    /// </summary>
    /// <param name="gameRunning">True when the plan has the game.</param>
    /// <returns>What happened.</returns>
    public PowerOutcome Update(bool gameRunning)
    {
        if (!Enabled)
        {
            return PowerOutcome.Nothing;
        }

        if (gameRunning && Current is null && !_failed)
        {
            return Activate();
        }

        if (!gameRunning)
        {
            _failed = false;
            return Current is null ? PowerOutcome.Nothing : Deactivate();
        }

        return PowerOutcome.Nothing;
    }

    /// <summary>Deactivates the session plan, if any, whatever the game does.</summary>
    /// <returns>What happened.</returns>
    public PowerOutcome Deactivate()
    {
        if (Current is not { } entry)
        {
            return PowerOutcome.Nothing;
        }

        var outcome = PowerRestore.Undo(power, entry);
        if (outcome.Settled)
        {
            journal.Remove(entry);
            return new PowerOutcome(PowerChange.Deactivated, $"power plan: back to {entry.PreviousSchemeName} ({entry.PreviousScheme}); session plan deleted");
        }

        return new PowerOutcome(PowerChange.DeactivateFailed, $"power plan: could not restore ({outcome.Status}, error {outcome.ErrorCode}); kept in the journal, run zsets restore");
    }

    private PowerOutcome Activate()
    {
        var active = power.GetActiveScheme();
        if (!active.IsOk)
        {
            return Fail($"cannot read the active plan ({Error(active.WithoutValue)})");
        }

        var previousName = power.GetSchemeName(active.Value) is { IsOk: true } n ? n.Value! : "unnamed plan";
        List<(PowerSettingId Id, uint Value)> settings;
        try
        {
            settings = [.. profile.Power.Resolve(plans)];
        }
        catch (PolicyException ex)
        {
            return Fail(ex.Message);
        }

        var entry = new PowerPlanEntry
        {
            RecordedAtUtc = time.GetUtcNow(),
            PreviousScheme = active.Value,
            PreviousSchemeName = previousName,
            SessionScheme = Guid.NewGuid(),
            SessionSchemeName = $"{SchemeNamePrefix} ({profile.Name})",
        };
        journal.Add(entry);

        var problem = Build(entry, settings);
        if (problem is null)
        {
            return new PowerOutcome(
                PowerChange.Activated,
                $"power plan: {entry.SessionSchemeName} active (copy of {previousName}, {string.Join(", ", settings.Select(s => $"{PowerSettings.Name(s.Id)}={s.Value}"))})");
        }

        // Undo what was done; if even that fails, the entry stays for zsets restore.
        var undo = PowerRestore.Undo(power, entry);
        if (undo.Settled)
        {
            journal.Remove(entry);
        }

        return Fail(problem + (undo.Settled ? string.Empty : "; cleanup failed, run zsets restore"));
    }

    private string? Build(PowerPlanEntry entry, List<(PowerSettingId Id, uint Value)> settings)
    {
        var step = power.DuplicateScheme(entry.PreviousScheme, entry.SessionScheme);
        if (!step.IsOk)
        {
            return $"cannot copy the active plan ({Error(step)})";
        }

        step = power.SetSchemeName(entry.SessionScheme, entry.SessionSchemeName);
        if (!step.IsOk)
        {
            return $"cannot name the session plan ({Error(step)})";
        }

        foreach (var (id, value) in settings)
        {
            foreach (var source in (PowerSource[])[PowerSource.AC, PowerSource.DC])
            {
                // Read first: writing a setting this Windows does not have would silently create a dead value.
                var current = power.ReadValue(entry.SessionScheme, id, source);
                if (!current.IsOk)
                {
                    return current.Status == ControlStatus.Gone
                        ? $"setting {PowerSettings.Name(id)} does not exist on this machine"
                        : $"cannot read {PowerSettings.Name(id)} ({Error(current.WithoutValue)})";
                }

                if (current.Value != value && power.WriteValue(entry.SessionScheme, id, source, value) is { IsOk: false } write)
                {
                    return $"cannot write {PowerSettings.Name(id)} {source} ({Error(write)})";
                }
            }
        }

        step = power.SetActiveScheme(entry.SessionScheme);
        return step.IsOk ? null : $"cannot activate the session plan ({Error(step)})";
    }

    private PowerOutcome Fail(string message)
    {
        _failed = true;
        return new PowerOutcome(PowerChange.ActivateFailed, $"power plan not changed: {message}");
    }

    private static string Error(ControlResult result) => result.Status switch
    {
        ControlStatus.AccessDenied => "access denied: try an elevated terminal",
        _ => $"{result.Status}, error {result.ErrorCode}",
    };
}

/// <summary>Undoes a <see cref="PowerPlanEntry"/>.</summary>
public static class PowerRestore
{
    /// <summary>
    /// Reactivates the previous plan if the session plan is still active (Balanced if the previous plan is gone), then
    /// deletes the session plan. If the user switched to another plan meanwhile, that choice is kept and only the
    /// session plan is deleted.
    /// </summary>
    /// <param name="power">Windows power calls.</param>
    /// <param name="entry">The entry.</param>
    /// <returns>The outcome; settled when the session plan is inactive and gone.</returns>
    public static RestoreOutcome Undo(IPowerControl power, PowerPlanEntry entry)
    {
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(entry);

        var active = power.GetActiveScheme();
        if (!active.IsOk)
        {
            return Outcome(entry, active.WithoutValue);
        }

        // The previous plan still active (the session plan was never activated) counts as restored; another plan means
        // the user switched meanwhile, and that choice is kept.
        var status = active.Value == entry.PreviousScheme ? RestoreStatus.Restored : RestoreStatus.ChangedByOthers;
        if (active.Value == entry.SessionScheme)
        {
            var back = power.SetActiveScheme(entry.PreviousScheme);
            if (back.Status == ControlStatus.Gone && entry.PreviousScheme != PowerSettings.BalancedScheme)
            {
                back = power.SetActiveScheme(PowerSettings.BalancedScheme);
            }

            if (!back.IsOk)
            {
                return Outcome(entry, back);
            }

            status = RestoreStatus.Restored;
        }

        var delete = power.DeleteScheme(entry.SessionScheme);
        return delete.IsOk || delete.Status == ControlStatus.Gone
            ? new RestoreOutcome(entry, status)
            : Outcome(entry, delete);
    }

    private static RestoreOutcome Outcome(JournalEntry entry, ControlResult result) => new(
        entry,
        result.Status == ControlStatus.AccessDenied ? RestoreStatus.AccessDenied : RestoreStatus.Failed,
        result.ErrorCode);
}
