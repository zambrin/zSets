using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.Topology;

namespace ZSets.Core.Watching;

/// <summary>What the service is doing.</summary>
public enum WatchState
{
    /// <summary>Waiting for a game of an enabled profile to start.</summary>
    Idle,
    /// <summary>A game is running and its profile is applied.</summary>
    Active,
    /// <summary>The user paused automatic applying; nothing is applied.</summary>
    Paused,
}

/// <summary>What one <see cref="AutoApplyController.Evaluate"/> call did, for the log.</summary>
/// <param name="Started">Profile whose game was detected in this call, or null.</param>
/// <param name="Applied">Outcome of every action tried.</param>
/// <param name="Released">Entries undone because their process left its side (ADR-0014).</param>
/// <param name="Ended">Profile whose game exited in this call, or null.</param>
/// <param name="Restored">Outcome of the final restore when a session ended.</param>
/// <param name="Notes">Plain-text notes (deferred sessions, profiles that do not fit the CPU).</param>
public sealed record WatchUpdate(
    string? Started,
    IReadOnlyList<ActionOutcome> Applied,
    IReadOnlyList<RestoreOutcome> Released,
    string? Ended,
    IReadOnlyList<RestoreOutcome> Restored,
    IReadOnlyList<string> Notes)
{
    /// <summary>An update in which nothing happened.</summary>
    public static WatchUpdate None { get; } = new(null, [], [], null, [], []);

    /// <summary>True when nothing happened.</summary>
    public bool IsEmpty => Started is null && Ended is null && Applied.Count == 0 && Released.Count == 0 && Restored.Count == 0 && Notes.Count == 0;
}

/// <summary>
/// The decisions of the zSets service (ADR-0016), with no Windows call in it: it is fed process snapshots and drives
/// <see cref="Applier"/> and <see cref="Restorer"/> through <see cref="IProcessControl"/>.
/// </summary>
/// <remarks>
/// <para>When a game of an enabled profile shows up in a snapshot, a journal session starts and the profile is applied;
/// every later snapshot releases and applies again (new background processes, the game chain growing or shrinking);
/// when the last game process is gone, everything is restored and the journal is deleted. Only one profile is active
/// at a time: the first enabled profile whose game is running wins.</para>
/// <para>Not thread-safe: the service calls it from one loop.</para>
/// </remarks>
public sealed class AutoApplyController
{
    private readonly CpuTopology _topology;
    private readonly IProcessControl _control;
    private readonly IJournalStore _store;
    private readonly TimeProvider _time;
    private readonly int _ownerProcessId;
    private readonly Func<int, bool> _heldByOthers;
    private readonly IPowerControl? _power;
    private readonly HashSet<string> _deferredNoted = new(StringComparer.Ordinal);
    private readonly HashSet<int> _skipped = [];
    private IReadOnlyList<Profile> _profiles = [];
    private JournalSession? _journal;
    private Applier? _applier;
    private PowerSession? _powerSession;
    private readonly bool _sessionPower;
    private Profile? _active;
    private IReadOnlyList<ProcessInfo> _gameProcesses = [];
    private DateTimeOffset? _activeSince;
    private bool _paused;

    /// <summary>Creates the controller.</summary>
    /// <param name="topology">This machine's CPU.</param>
    /// <param name="control">Windows calls.</param>
    /// <param name="store">Where the journal lives.</param>
    /// <param name="time">Clock.</param>
    /// <param name="ownerProcessId">ID of the service process, written into the journal.</param>
    /// <param name="heldByOthers">
    /// Tells whether another zSets (a holding <c>zsets apply</c>) already steers the given Windows session; the service
    /// then leaves that session alone. Null means never.
    /// </param>
    /// <param name="power">
    /// Power plan calls, for profiles with a session power plan (ADR-0015). Null leaves the power plan alone, and a
    /// power entry in a journal then stays for a later restore.
    /// </param>
    /// <param name="sessionPower">
    /// False when a <see cref="PowerCoordinator"/> runs the power plan (the service, ADR-0020): the controller then only
    /// uses <paramref name="power"/> to undo power entries an older build left in its journal.
    /// </param>
    public AutoApplyController(
        CpuTopology topology,
        IProcessControl control,
        IJournalStore store,
        TimeProvider time,
        int ownerProcessId,
        Func<int, bool>? heldByOthers = null,
        IPowerControl? power = null,
        bool sessionPower = true)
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
        _heldByOthers = heldByOthers ?? (_ => false);
        _power = power;
        _sessionPower = sessionPower;
    }

    /// <summary>The current state.</summary>
    public WatchState State => _paused ? WatchState.Paused : _active is null ? WatchState.Idle : WatchState.Active;

    /// <summary>The enabled profiles, in priority order.</summary>
    public IReadOnlyList<Profile> Profiles => _profiles;

    /// <summary>Executables of every enabled profile: Process Sets rules never take these processes.</summary>
    public IReadOnlyList<string> GameExecutables => [.. _profiles.SelectMany(p => p.Executables)];

    /// <summary>The applied profile, or null.</summary>
    public Profile? Active => _active;

    /// <summary>Name of the applied profile, or null.</summary>
    public string? ActiveProfile => _active?.Name;

    /// <summary>The game processes of the applied profile, from the last snapshot.</summary>
    public IReadOnlyList<ProcessInfo> GameProcesses => _gameProcesses;

    /// <summary>When the applied profile started.</summary>
    public DateTimeOffset? ActiveSinceUtc => _activeSince;

    /// <summary>Number of changes recorded in the journal right now.</summary>
    public int JournalEntries => _journal?.Entries.Count ?? 0;

    /// <summary>
    /// Undoes a journal left by an earlier run that did not end cleanly (the service was killed, the PC lost power).
    /// Call it once at start, before the first <see cref="Evaluate"/>.
    /// </summary>
    /// <returns>The outcomes, or null when there was no journal.</returns>
    public IReadOnlyList<RestoreOutcome>? Recover()
    {
        if (_journal is not null)
        {
            throw new InvalidOperationException("Recover runs before any session starts.");
        }

        var leftover = JournalSession.Open(_store);
        return leftover is null ? null : Restorer.Restore(_control, leftover, _power);
    }

    /// <summary>
    /// Checks every profile against this CPU and makes them the enabled list. A running session whose profile is no
    /// longer enabled ends at once.
    /// </summary>
    /// <param name="profiles">Profiles in priority order.</param>
    /// <returns>What ending the session did, if one ended.</returns>
    /// <exception cref="PolicyException">A profile is invalid or does not fit this CPU; nothing changes.</exception>
    public WatchUpdate SetProfiles(IReadOnlyList<Profile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var duplicate = profiles.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new PolicyException($"Profile {duplicate.Key} is listed twice.");
        }

        foreach (var profile in profiles)
        {
            // Planning with no processes checks the profile and that its cores exist on this CPU.
            _ = PolicyEngine.Plan(_topology, profile, [], 0);
        }

        _profiles = [.. profiles];
        _deferredNoted.Clear();
        if (_active is not null && !_profiles.Any(p => p.Name == _active.Name))
        {
            return EndSession($"profile {_active.Name} was disabled");
        }

        return WatchUpdate.None;
    }

    /// <summary>Stops applying: ends the running session (restoring everything) and ignores games until <see cref="Resume"/>.</summary>
    /// <returns>What ending the session did.</returns>
    public WatchUpdate Pause()
    {
        _paused = true;
        return _active is null ? WatchUpdate.None : EndSession("paused");
    }

    /// <summary>Applies automatically again from the next <see cref="Evaluate"/>.</summary>
    public void Resume()
    {
        _paused = false;
        _deferredNoted.Clear();
    }

    /// <summary>Ends the running session, restoring everything. Used when the service stops.</summary>
    /// <param name="reason">Why, for the log.</param>
    /// <returns>What it did.</returns>
    public WatchUpdate Stop(string reason) => _active is null ? WatchUpdate.None : EndSession(reason);

    /// <summary>
    /// Ends the running session now, restoring everything, and leaves those game processes alone until they exit; a new
    /// start of the game is applied again. Unlike <see cref="Pause"/> it is not sticky (pipe <c>restoreNow</c>).
    /// </summary>
    /// <returns>What it did.</returns>
    public WatchUpdate RestoreNow()
    {
        if (_active is null)
        {
            return WatchUpdate.None;
        }

        _skipped.UnionWith(_gameProcesses.Select(p => p.Id));
        return EndSession($"{_active.Name}: restored on request");
    }

    /// <summary>
    /// Looks at a fresh process snapshot: starts, updates or ends the session. Cheap when nothing is going on, so the
    /// service calls it on every batch of process start/stop events.
    /// </summary>
    /// <param name="processes">Every running process.</param>
    /// <param name="leaveAlone">Processes owned by Process Sets rules, which the session never touches (ADR-0019).</param>
    /// <returns>What it did.</returns>
    public WatchUpdate Evaluate(IReadOnlyList<ProcessInfo> processes, IReadOnlySet<int>? leaveAlone = null)
    {
        ArgumentNullException.ThrowIfNull(processes);
        if (_paused)
        {
            return WatchUpdate.None;
        }

        if (_skipped.Count > 0)
        {
            _skipped.IntersectWith(processes.Select(p => p.Id));
        }

        var notes = new List<string>();
        WatchUpdate? ended = null;
        if (_active is not null)
        {
            var plan = PolicyEngine.Plan(_topology, _active, processes, SessionOf(_active, processes) ?? 0, leaveAlone);
            if (plan.GameProcesses.Count > 0)
            {
                _gameProcesses = plan.GameProcesses;
                var running = processes.Select(p => p.Id).ToList();
                var released = _applier!.Release(plan, running);
                var applied = _applier.Apply(plan, running);
                return new WatchUpdate(null, applied, released, null, [], PowerNotes(true));
            }

            ended = EndSession($"{_active.Name}: game exited");
        }

        var started = TryStart(processes, notes, leaveAlone);
        if (ended is null)
        {
            return started ?? (notes.Count == 0 ? WatchUpdate.None : WatchUpdate.None with { Notes = notes });
        }

        return started is null
            ? ended with { Notes = [.. ended.Notes, .. notes] }
            : started with { Ended = ended.Ended, Restored = ended.Restored, Notes = [.. ended.Notes, .. started.Notes] };
    }

    private WatchUpdate? TryStart(IReadOnlyList<ProcessInfo> processes, List<string> notes, IReadOnlySet<int>? leaveAlone)
    {
        foreach (var profile in _profiles)
        {
            if (_skipped.Count > 0
                && processes.Where(p => ProcessNamePattern.FirstMatch(profile.Executables, p.Name) is not null).ToList() is { Count: > 0 } games
                && games.All(p => _skipped.Contains(p.Id)))
            {
                continue;
            }

            if (SessionOf(profile, processes) is not { } session)
            {
                _deferredNoted.Remove(profile.Name);
                continue;
            }

            if (_heldByOthers(session))
            {
                if (_deferredNoted.Add(profile.Name))
                {
                    notes.Add($"{profile.Name}: game running, but a zsets apply already holds session {session}; leaving it alone");
                }

                continue;
            }

            _deferredNoted.Remove(profile.Name);
            return StartSession(profile, processes, session, notes, leaveAlone);
        }

        return null;
    }

    private WatchUpdate StartSession(
        Profile profile, IReadOnlyList<ProcessInfo> processes, int session, List<string> notes, IReadOnlySet<int>? leaveAlone)
    {
        // Entries a previous session could not undo stay in the stored journal: retry them, and keep any that still
        // fail in the new session so nothing is forgotten.
        if (JournalSession.Open(_store) is { } leftover && leftover.Entries.Count > 0)
        {
            Restorer.Restore(_control, leftover, _power);
            if (leftover.Entries.Count > 0)
            {
                notes.Add($"{leftover.Entries.Count} change(s) from an earlier session could not be undone; they stay in the journal");
            }
        }

        _journal = JournalSession.Open(_store) ?? JournalSession.Start(_store, profile.Name, _ownerProcessId, _time);
        _applier = new Applier(_control, _journal, _time);
        _powerSession = _power is null || !_sessionPower ? null : new PowerSession(_power, _journal, profile, _time);
        _active = profile;
        _activeSince = _time.GetUtcNow();

        var plan = PolicyEngine.Plan(_topology, profile, processes, session, leaveAlone);
        _gameProcesses = plan.GameProcesses;
        var running = processes.Select(p => p.Id).ToList();
        var released = _applier.Release(plan, running);
        var applied = _applier.Apply(plan, running);
        notes.AddRange(PowerNotes(true));
        return new WatchUpdate(profile.Name, applied, released, null, [], notes);
    }

    private WatchUpdate EndSession(string reason)
    {
        var name = _active!.Name;
        // The restore also undoes the session power plan: its entry is in the same journal.
        var restored = Restorer.Restore(_control, _journal!, _power);
        _powerSession = null;
        var notes = new List<string> { reason };
        if (_journal!.Entries.Count > 0)
        {
            notes.Add($"{_journal.Entries.Count} change(s) could not be undone; they stay in the journal for the next try");
        }

        _journal = null;
        _applier = null;
        _active = null;
        _activeSince = null;
        _gameProcesses = [];
        return new WatchUpdate(null, [], [], name, restored, notes);
    }

    /// <summary>Keeps the session power plan on while the game runs (ADR-0015); a line for the log when it changed.</summary>
    private List<string> PowerNotes(bool gameRunning) =>
        _powerSession?.Update(gameRunning) is { Change: not PowerChange.None } outcome ? [outcome.Message] : [];

    /// <summary>
    /// The Windows session of the profile's game, or null when it is not running. Games run in a user session, so
    /// processes in session 0 (services) never start a session.
    /// </summary>
    private static int? SessionOf(Profile profile, IReadOnlyList<ProcessInfo> processes) =>
        processes
            .Where(p => p.SessionId != 0 && p.Id > 4 && ProcessNamePattern.FirstMatch(profile.Executables, p.Name) is not null)
            .OrderBy(p => p.Id)
            .Select(p => (int?)p.SessionId)
            .FirstOrDefault();
}
