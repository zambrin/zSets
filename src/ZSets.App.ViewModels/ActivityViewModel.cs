using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>How a change is marked in the list.</summary>
public enum ActivityTone
{
    /// <summary>Plain.</summary>
    Neutral,

    /// <summary>A game was optimized.</summary>
    Success,

    /// <summary>Paused.</summary>
    Warning,

    /// <summary>Something went wrong.</summary>
    Error,
}

/// <summary>One logged change, in plain words.</summary>
/// <param name="Seq">The service's sequence number.</param>
/// <param name="At">When.</param>
/// <param name="Kind">The event kind.</param>
/// <param name="Profile">The profile it is about, or null.</param>
/// <param name="Title">Plain title, such as "Optimized cs2-zsets".</param>
/// <param name="Message">The service's words.</param>
/// <param name="Tone">How it is marked.</param>
public sealed record ActivityRow(long Seq, DateTimeOffset At, string Kind, string? Profile, string Title, string Message, ActivityTone Tone)
{
    /// <summary>When, in local time, for the list.</summary>
    public string When => At.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>A game session: from its "applied" to its "restored" (or a pause).</summary>
/// <param name="Profile">The profile.</param>
/// <param name="Started">When it was applied.</param>
/// <param name="Ended">When it was undone; null while it runs or when the log does not say.</param>
/// <param name="Unfinished">
/// The log has no end for it (the service stopped without a record, for example on a power loss) and it is not the
/// session running now. The service undoes such changes from its journal at its next start.
/// </param>
public sealed record GameSession(string Profile, DateTimeOffset Started, DateTimeOffset? Ended, bool Unfinished = false)
{
    /// <summary>Running now.</summary>
    public bool IsRunning => Ended is null && !Unfinished;

    /// <summary>How long it lasted; null while it runs.</summary>
    public TimeSpan? Duration => Ended - Started;

    /// <summary>One line for the list.</summary>
    public string Detail
    {
        get
        {
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            var start = Started.ToLocalTime().ToString("g", culture);
            if (Unfinished)
            {
                return $"{start}, the end was not recorded; zSets undoes what is left when the service starts";
            }

            return Duration is { } d
                ? $"{start}, {(d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes} min" : $"{Math.Max(1, (int)Math.Round(d.TotalMinutes))} min")}, everything undone"
                : $"{start}, running now";
        }
    }
}

/// <summary>Picks where to save a file (the window's <c>FileSavePicker</c>).</summary>
public interface IFileSavePicker
{
    /// <summary>Asks the user. Call on the UI thread.</summary>
    /// <param name="suggestedName">File name to suggest.</param>
    /// <returns>The full path, or null when the user cancelled.</returns>
    Task<string?> PickAsync(string suggestedName);
}

/// <summary>
/// Activity (ui-design.md "Activity"): the service's log as game sessions and a list of changes, live while the app
/// runs, and Export diagnostics. Loaded the first time the page opens; reloaded after a reconnect.
/// </summary>
public sealed class ActivityViewModel : ObservableObject
{
    /// <summary>Most pages read at once, a guard against a service that never ends a page.</summary>
    private const int MaxPages = 20;

    private readonly AppState _state;
    private readonly IFileSavePicker _picker;
    private readonly HashSet<long> _seqs = [];
    private readonly List<ServiceEvent> _queued = [];
    private int _loads;
    private IReadOnlyList<GameSession> _sessions = [];
    private bool _activated;
    private bool _loaded;
    private bool _isLoading;
    private int _loadRequest;
    private string? _errorText;
    private string? _exportText;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="picker">Picks where diagnostics go.</param>
    public ActivityViewModel(AppState state, IFileSavePicker picker)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(picker);
        _state = state;
        _picker = picker;
        ExportCommand = new AsyncRelayCommand(ExportAsync);
        _state.EventArrived += OnEvent;
    }

    /// <summary>Changes, newest first, at most what the service keeps.</summary>
    public ObservableCollection<ActivityRow> Changes { get; } = [];

    /// <summary>Game sessions, newest first.</summary>
    public IReadOnlyList<GameSession> Sessions
    {
        get => _sessions;
        private set
        {
            if (SetProperty(ref _sessions, value))
            {
                OnPropertyChanged(nameof(HasSessions));
            }
        }
    }

    /// <summary>At least one game session is in the log.</summary>
    public bool HasSessions => _sessions.Count > 0;

    /// <summary>Nothing logged yet (after a load).</summary>
    public bool IsEmpty => _loaded && Changes.Count == 0;

    /// <summary>A load is running.</summary>
    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }

    /// <summary>The last load failed, in the service's words.</summary>
    public string? ErrorText { get => _errorText; private set => SetProperty(ref _errorText, value); }

    /// <summary>What the last export did, or null.</summary>
    public string? ExportText { get => _exportText; private set => SetProperty(ref _exportText, value); }

    /// <summary>Asks the service for a diagnostics zip and saves it where the user picks.</summary>
    public IAsyncRelayCommand ExportCommand { get; }

    /// <summary>The page opened: loads the log the first time (or after a failed load). Call on the UI thread.</summary>
    /// <returns>When loaded.</returns>
    public Task ActivateAsync()
    {
        _activated = true;
        return _loaded ? Task.CompletedTask : LoadAsync(full: true);
    }

    private void OnEvent(object? sender, ServiceEvent e)
    {
        if (!_activated)
        {
            return;
        }

        if (e.Seq == 0)
        {
            if (e.Kind == "connected")
            {
                // The log may have been replaced (service reinstalled): read it again from the start.
                _ = LoadAsync(full: true);
            }

            return;
        }

        if (_loads > 0)
        {
            // A load is on its way: what it misses arrives here, so merge after it instead of starting another.
            _queued.Add(e);
            return;
        }

        var newest = Changes.Count == 0 ? 0 : Changes[0].Seq;
        if (_loaded && e.Seq > newest + 1)
        {
            _ = LoadAsync(full: false);
            return;
        }

        Merge([e]);
    }

    private async Task LoadAsync(bool full)
    {
        var request = ++_loadRequest;
        var since = full || Changes.Count == 0 ? 0 : Changes[0].Seq;
        var shown = full ? _seqs.ToHashSet() : [];
        _loads++;
        IsLoading = true;
        var events = new List<ServiceEvent>();
        var error = await _state.TryAsync(async c =>
        {
            for (var page = 0; page < MaxPages; page++)
            {
                var result = await c.GetActivityAsync(since).ConfigureAwait(false);
                events.AddRange(result.Events);
                if (result.Events.Count < ActivityLog.PageSize)
                {
                    break;
                }

                since = result.Events[^1].Seq;
            }
        }).ConfigureAwait(false);

        var done = new TaskCompletionSource();
        _state.Post(() =>
        {
            if (request == _loadRequest)
            {
                IsLoading = false;
                ErrorText = error;
            }

            if (error is null)
            {
                if (full)
                {
                    // The log replaces what was shown (it may have started again at 1); events that arrived while
                    // loading stay.
                    for (var i = Changes.Count - 1; i >= 0; i--)
                    {
                        if (shown.Contains(Changes[i].Seq))
                        {
                            _seqs.Remove(Changes[i].Seq);
                            Changes.RemoveAt(i);
                        }
                    }
                }

                _loaded = true;
                Merge(events);
            }

            if (--_loads == 0 && _queued.Count > 0)
            {
                var queued = _queued.ToList();
                _queued.Clear();
                Merge(queued);
            }

            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    /// <summary>Adds events not shown yet at their place (newest first) and keeps the newest the service keeps.</summary>
    private void Merge(IEnumerable<ServiceEvent> events)
    {
        foreach (var e in events.OrderBy(e => e.Seq))
        {
            if (!_seqs.Add(e.Seq))
            {
                continue;
            }

            var at = 0;
            while (at < Changes.Count && Changes[at].Seq > e.Seq)
            {
                at++;
            }

            Changes.Insert(at, Row(e));
        }

        while (Changes.Count > ActivityLog.Keep)
        {
            _seqs.Remove(Changes[^1].Seq);
            Changes.RemoveAt(Changes.Count - 1);
        }

        Sessions = BuildSessions(Changes, _state.Status is { State: WatchState.Active, ActiveProfile: { } active } ? active : null);
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static ActivityRow Row(ServiceEvent e)
    {
        var (title, tone) = e.Kind switch
        {
            ServiceEventKinds.Applied => (e.Profile is null ? "Optimized a game" : $"Optimized {e.Profile}", ActivityTone.Success),
            ServiceEventKinds.Restored => (e.Profile is null ? "Undone" : $"Undone: {e.Profile}", ActivityTone.Neutral),
            ServiceEventKinds.Paused => ("Paused", ActivityTone.Warning),
            ServiceEventKinds.Resumed => ("Resumed", ActivityTone.Neutral),
            ServiceEventKinds.ProfilesChanged => ("Games on Auto changed", ActivityTone.Neutral),
            ServiceEventKinds.ProfileSaved => ($"Saved {e.Profile}", ActivityTone.Neutral),
            ServiceEventKinds.ProfileDeleted => ($"Deleted {e.Profile}", ActivityTone.Neutral),
            ServiceEventKinds.ProcessSetsChanged => ("Apps changed", ActivityTone.Neutral),
            ServiceEventKinds.PowerPlansChanged => ("Power plans changed", ActivityTone.Neutral),
            ServiceEventKinds.Problem => ("Something went wrong", ActivityTone.Error),
            _ => (e.Kind, ActivityTone.Neutral),
        };
        return new ActivityRow(e.Seq, e.At, e.Kind, e.Profile, title.Trim(), e.Message, tone);
    }

    /// <summary>
    /// The service runs one game session at a time, so a new "applied" while one is open means the open one ended
    /// without a record. The last open one runs only if the status says so.
    /// </summary>
    private static List<GameSession> BuildSessions(IEnumerable<ActivityRow> newestFirst, string? activeProfile)
    {
        var sessions = new List<GameSession>();
        int? open = null;
        foreach (var row in newestFirst.Reverse())
        {
            if (row.Kind == ServiceEventKinds.Applied && row.Profile is not null)
            {
                if (open is { } previous)
                {
                    sessions[previous] = sessions[previous] with { Unfinished = true };
                }

                open = sessions.Count;
                sessions.Add(new GameSession(row.Profile, row.At, null));
            }
            else if (open is { } index
                && (row.Kind == ServiceEventKinds.Paused
                    || (row.Kind == ServiceEventKinds.Restored && string.Equals(sessions[index].Profile, row.Profile, StringComparison.OrdinalIgnoreCase))))
            {
                sessions[index] = sessions[index] with { Ended = row.At };
                open = null;
            }
        }

        if (open is { } last && !string.Equals(sessions[last].Profile, activeProfile, StringComparison.OrdinalIgnoreCase))
        {
            sessions[last] = sessions[last] with { Unfinished = true };
        }

        sessions.Reverse();
        return sessions;
    }

    private async Task ExportAsync()
    {
        _state.Post(() => ExportText = "Collecting diagnostics…");
        DiagnosticsResult? zip = null;
        var error = await _state.TryAsync(async c => zip = await c.ExportDiagnosticsAsync().ConfigureAwait(false)).ConfigureAwait(false);
        string? text = null;
        if (error is null && zip is not null)
        {
            try
            {
                var path = await _state.OnUiAsync(() => _picker.PickAsync(zip.FileName)).ConfigureAwait(false);
                if (path is not null)
                {
                    await File.WriteAllBytesAsync(path, zip.Data).ConfigureAwait(false);
                    text = $"Saved to {path}";
                }
            }
#pragma warning disable CA1031 // The picker (COM) and the file system fail in many ways; the page says why, never crashes.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                error = ex.Message;
            }
        }

        _state.Post(() => ExportText = error is null ? text : $"Diagnostics were not saved: {error}");
    }
}
