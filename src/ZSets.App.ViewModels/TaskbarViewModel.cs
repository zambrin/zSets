using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>An app notification: a title, a line of text and one action (ui-design.md "Tray, notifications and start-up").</summary>
/// <param name="Title">Title.</param>
/// <param name="Body">Text.</param>
/// <param name="ActionLabel">The button's label.</param>
/// <param name="Action">What the button and a click on the notification do.</param>
public sealed record AppNotice(string Title, string Body, string ActionLabel, AppCommand Action);

/// <summary>Shows app notifications.</summary>
public interface INotifier
{
    /// <summary>Shows a notification.</summary>
    /// <param name="notice">The notification.</param>
    void Show(AppNotice notice);
}

/// <summary>The badge on the app's taskbar button.</summary>
public interface ITaskbarBadge
{
    /// <summary>Shows the "playing" badge, or clears it.</summary>
    /// <param name="playing">Show it.</param>
    void SetPlaying(bool playing);
}

/// <summary>One jump list entry.</summary>
/// <param name="Title">What the entry says.</param>
/// <param name="Description">Its tooltip.</param>
/// <param name="Command">What it runs (passed to the app as command-line arguments).</param>
public sealed record JumpEntry(string Title, string Description, AppCommand Command);

/// <summary>What the jump list shows.</summary>
/// <param name="RecentGames">The "Recent games" category, newest first.</param>
/// <param name="Tasks">The tasks.</param>
public sealed record JumpListContent(IReadOnlyList<JumpEntry> RecentGames, IReadOnlyList<JumpEntry> Tasks)
{
    /// <summary>A key that changes when the visible content changes.</summary>
    public string Key => string.Join('\n', RecentGames.Concat(Tasks).Select(e => $"{e.Title}\t{e.Command}"));
}

/// <summary>Writes the app's jump list.</summary>
public interface IJumpList
{
    /// <summary>Replaces the jump list.</summary>
    /// <param name="content">What it shows.</param>
    /// <returns>Commands of entries the user removed from the list since the last update (the shell refuses them).</returns>
    IReadOnlyList<AppCommand> Update(JumpListContent content);
}

/// <summary>One tray menu line. <c>-</c> is a separator; a line without a command is a disabled status line.</summary>
/// <param name="Text">What it says.</param>
/// <param name="Command">What it runs, or null.</param>
public sealed record TrayItem(string Text, AppCommand? Command)
{
    /// <summary>The separator.</summary>
    public static readonly TrayItem Separator = new("-", null);

    /// <summary>This line is a separator.</summary>
    public bool IsSeparator => Text == "-";
}

/// <summary>
/// Everything zSets shows outside its window: the tray icon and menu, notifications, the taskbar badge and the jump
/// list (docs/plans/0017-app.md, part 5). It reads the store and runs commands; the views only draw what it says.
/// </summary>
public sealed class TaskbarViewModel : ObservableObject
{
    /// <summary>How many games the jump list remembers.</summary>
    public const int RecentGamesKept = 5;

    private const string MadeInApp = " (made in the zSets app)";

    private readonly AppState _state;
    private readonly HomeViewModel _home;
    private readonly AppSettingsStore _store;
    private readonly INotifier _notifier;
    private readonly ITaskbarBadge _badge;
    private readonly IJumpList _jumpList;
    private string? _session;
    private bool? _badgeShown;
    private string? _jumpKey;
    private string _toolTip = "zSets";
    private IReadOnlyList<TrayItem> _trayItems = [];

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="home">Home, for the status words and the pause, resume and undo commands.</param>
    /// <param name="store">The app's settings.</param>
    /// <param name="notifier">Shows notifications.</param>
    /// <param name="badge">The taskbar badge.</param>
    /// <param name="jumpList">The jump list.</param>
    public TaskbarViewModel(AppState state, HomeViewModel home, AppSettingsStore store, INotifier notifier, ITaskbarBadge badge, IJumpList jumpList)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(badge);
        ArgumentNullException.ThrowIfNull(jumpList);
        _state = state;
        _home = home;
        _store = store;
        _notifier = notifier;
        _badge = badge;
        _jumpList = jumpList;
        _state.EventArrived += (_, e) => OnEvent(e);
        _home.PropertyChanged += OnHomeChanged;
        _store.Changed += (_, _) => UpdateBadge();
        _state.PropertyChanged += (_, e) =>
        {
            // Game names come from the profiles, which often load after the first event.
            if (e.PropertyName == nameof(AppState.Profiles) && _jumpKey is not null)
            {
                UpdateJumpList();
            }
            else if (e.PropertyName == nameof(AppState.Connection))
            {
                // A lost service sends no event: the badge must not keep saying a game is optimized.
                UpdateBadge();
            }
        };
        UpdateTray();
    }

    /// <summary>Raised for commands the window carries out: show it, open a page or a game.</summary>
    public event EventHandler<AppCommand>? ShowRequested;

    /// <summary>Raised when the user chose Exit.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>The tray icon's tooltip.</summary>
    public string ToolTip { get => _toolTip; private set => SetProperty(ref _toolTip, value); }

    /// <summary>The tray menu.</summary>
    public IReadOnlyList<TrayItem> TrayItems { get => _trayItems; private set => SetProperty(ref _trayItems, value); }

    /// <summary>Runs a command from the tray, the jump list, a notification or a second launch. Call on the UI thread.</summary>
    /// <param name="command">The command.</param>
    /// <returns>When the service answered, for service commands.</returns>
    public Task RunAsync(AppCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        switch (command.Kind)
        {
            case AppCommandKind.Pause:
                return _home.PauseCommand.ExecuteAsync(null);
            case AppCommandKind.Resume:
                return _home.ResumeCommand.ExecuteAsync(null);
            case AppCommandKind.RestoreNow:
                return _home.RestoreNowCommand.ExecuteAsync(null);
            case AppCommandKind.Exit:
                ExitRequested?.Invoke(this, EventArgs.Empty);
                return Task.CompletedTask;
            default:
                ShowRequested?.Invoke(this, command);
                return Task.CompletedTask;
        }
    }

    /// <summary>The window was closed to the tray: the first time, say where zSets went.</summary>
    public void WindowHidden()
    {
        if (_store.Current.TrayHintShown)
        {
            return;
        }

        _ = _store.Update(s => s with { TrayHintShown = true });
        Notify(new AppNotice(
            "zSets is still running",
            "It keeps looking after your games from the tray. Exit is in the tray icon's menu.",
            "Open zSets",
            AppCommand.Show));
    }

    private void OnHomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HomeViewModel.BannerTitle) or nameof(HomeViewModel.IsPaused) or nameof(HomeViewModel.IsGameActive))
        {
            UpdateTray();
        }
    }

    private void OnEvent(ServiceEvent e)
    {
        var status = _state.Status;
        var active = status is { State: WatchState.Active, ActiveProfile: { } profile } ? profile : null;
        if (e.Seq <= 0)
        {
            // The client's own "connected": a game already running was announced before (or before the app started).
            _session = active;
        }
        else if (e.Kind == ServiceEventKinds.Applied && active is not null)
        {
            if (!string.Equals(_session, active, StringComparison.OrdinalIgnoreCase))
            {
                _session = active;
                Remember(active);
                Notify(new AppNotice($"{TitleOf(active)} is optimized", "It runs on its cores. Everything is undone when it exits.", "Pause", AppCommand.Pause));
            }
        }
        else if (e.Kind == ServiceEventKinds.Restored)
        {
            // The session's own name first: the event's may be a reason ("profile x was disabled").
            var ended = _session ?? e.Profile;
            _session = active;
            if (ended is not null)
            {
                Notify(new AppNotice($"Changes undone for {TitleOf(ended)}", "Everything zSets changed for it is back as it was.", "Activity", AppCommand.OpenPage("activity")));
            }
        }
        else if (e.Kind == ServiceEventKinds.Problem)
        {
            _notifier.Show(new AppNotice("zSets needs a look", e.Message, "Activity", AppCommand.OpenPage("activity")));
        }
        else if (active is null)
        {
            _session = null;
        }

        UpdateBadge();
        UpdateJumpList();
    }

    private void Notify(AppNotice notice)
    {
        if (_store.Current.Notifications)
        {
            _notifier.Show(notice);
        }
    }

    private void Remember(string profile)
    {
        var recent = _store.Current.RecentGames;
        if (recent.Count > 0 && string.Equals(recent[0], profile, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        IReadOnlyList<string> next = [profile, .. recent.Where(p => !string.Equals(p, profile, StringComparison.OrdinalIgnoreCase)).Take(RecentGamesKept - 1)];
        _ = _store.Update(s => s with { RecentGames = next });
    }

    private void UpdateBadge()
    {
        var show = _store.Current.TaskbarBadge && _state.Connection == ConnectionState.Connected &&
            _state.Status is { State: WatchState.Active, ActiveProfile: not null };
        if (_badgeShown != show)
        {
            _badgeShown = show;
            _badge.SetPlaying(show);
        }
    }

    private void UpdateJumpList()
    {
        var paused = _state.Status?.State == WatchState.Paused;
        var content = new JumpListContent(
            [.. _store.Current.RecentGames.Select(p => new JumpEntry(TitleOf(p), "Open this game's settings in zSets", AppCommand.OpenGame(p)))],
            [
                paused
                    ? new JumpEntry("Resume optimization", "Let zSets look after your games again", AppCommand.Resume)
                    : new JumpEntry("Pause optimization", "Undo everything and change nothing until you resume", AppCommand.Pause),
                new JumpEntry("Activity", "What zSets did and when", AppCommand.OpenPage("activity")),
            ]);
        if (content.Key == _jumpKey)
        {
            return;
        }

        _jumpKey = content.Key;
        var removed = _jumpList.Update(content)
            .Where(c => c.Kind == AppCommandKind.OpenGame && c.Argument is not null)
            .Select(c => c.Argument!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (removed.Count > 0 && _store.Current.RecentGames.Any(removed.Contains))
        {
            // Removed by the user: never offered again until it is played again; rewrite without it.
            _ = _store.Update(s => s with { RecentGames = [.. s.RecentGames.Where(p => !removed.Contains(p))] });
            UpdateJumpList();
        }
    }

    private void UpdateTray()
    {
        ToolTip = $"zSets: {_home.BannerTitle}";
        var items = new List<TrayItem> { new(_home.BannerTitle, null), TrayItem.Separator };
        if (_state.Connection == ConnectionState.Connected && _state.Status is not null)
        {
            items.Add(_home.IsPaused ? new TrayItem("Resume optimization", AppCommand.Resume) : new TrayItem("Pause optimization", AppCommand.Pause));
            if (_home.IsGameActive)
            {
                items.Add(new TrayItem("Undo changes now", AppCommand.RestoreNow));
            }

            items.Add(TrayItem.Separator);
        }

        items.Add(new TrayItem("Open zSets", AppCommand.Show));
        items.Add(new TrayItem("Activity", AppCommand.OpenPage("activity")));
        items.Add(TrayItem.Separator);
        items.Add(new TrayItem("Exit", AppCommand.Exit));
        if (!items.SequenceEqual(TrayItems))
        {
            TrayItems = items;
        }
    }

    /// <summary>The game's name: from a profile the app made, else its exe, else the profile's name.</summary>
    private string TitleOf(string profile)
    {
        var summary = _state.Profiles.FirstOrDefault(p => string.Equals(p.Name, profile, StringComparison.OrdinalIgnoreCase));
        if (summary?.Description is { } description && description.EndsWith(MadeInApp, StringComparison.Ordinal))
        {
            return description[..^MadeInApp.Length];
        }

        return summary is { Executables.Count: > 0 } && !summary.Executables[0].Contains('*', StringComparison.Ordinal)
            ? Path.GetFileNameWithoutExtension(summary.Executables[0])
            : profile;
    }
}
