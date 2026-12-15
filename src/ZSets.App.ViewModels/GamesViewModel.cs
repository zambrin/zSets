using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZSets.Core.Policies;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>A game on the Games page: one profile.</summary>
/// <param name="Name">Profile name.</param>
/// <param name="Title">The game's name (from the store, the profile's description or the exe).</param>
/// <param name="IsSaved">Made by the user (editable); shipped profiles open read-only.</param>
/// <param name="IsAuto">The service looks after it now.</param>
/// <param name="IsPlaying">The game runs and is optimized now.</param>
/// <param name="Fits">The profile fits this CPU.</param>
/// <param name="Problem">Why it does not fit, or null.</param>
/// <param name="Art">Cover, hero and logo; any may be missing.</param>
public sealed record GameCard(string Name, string Title, bool IsSaved, bool IsAuto, bool IsPlaying, bool Fits, string? Problem, GameArt Art)
{
    /// <summary>The first letter of the title, for a card without a cover.</summary>
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";

    /// <summary>Where the profile comes from, in plain words.</summary>
    public string Origin => IsSaved ? $"Yours · {Name}" : $"Built in · {Name}";
}

/// <summary>Games: which games zSets looks after (ui-design.md "Screens", docs/plans/0017-app.md part 3).</summary>
public sealed class GamesViewModel : ObservableObject
{
    private const string MadeInApp = " (made in the zSets app)";

    private readonly AppState _state;
    private readonly IGameLibrary _library;
    private readonly Func<Action, Task> _background;
    private readonly Dictionary<string, GameInfo?> _info = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<GameCard> _games = [];
    private GameCard? _featured;
    private string? _pendingOpen;
    private GameSettingsViewModel? _settings;
    private string? _errorText;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="library">Where game names and art come from.</param>
    /// <param name="background">Runs file work off the UI thread (<see cref="Task.Run(Action)"/> when null).</param>
    public GamesViewModel(AppState state, IGameLibrary library, Func<Action, Task>? background = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(library);
        _state = state;
        _library = library;
        _background = background ?? Task.Run;
        _state.PropertyChanged += OnStateChanged;
        Update();
    }

    /// <summary>Saved profiles first, then shipped ones, each by title.</summary>
    public IReadOnlyList<GameCard> Games { get => _games; private set => SetProperty(ref _games, value); }

    /// <summary>The banner: the game playing now, else the first game on auto that has hero art.</summary>
    public GameCard? Featured { get => _featured; private set => SetProperty(ref _featured, value); }

    /// <summary>No profiles yet (or not loaded).</summary>
    public bool IsEmpty => Games.Count == 0;

    /// <summary>The open Game settings page, or null for the list.</summary>
    public GameSettingsViewModel? Settings
    {
        get => _settings;
        private set
        {
            var old = _settings;
            if (SetProperty(ref _settings, value))
            {
                old?.Detach();
                OnPropertyChanged(nameof(IsSettingsOpen));
            }
        }
    }

    /// <summary>Game settings is open.</summary>
    public bool IsSettingsOpen => Settings is not null;

    /// <summary>The last failed action, in the service's words, or null.</summary>
    public string? ErrorText { get => _errorText; private set => SetProperty(ref _errorText, value); }

    /// <summary>Turns "Optimize automatically" on or off for a game.</summary>
    /// <param name="name">Profile name.</param>
    /// <param name="on">On or off.</param>
    /// <returns>A task.</returns>
    public async Task SetAutoAsync(string name, bool on)
    {
        var error = await _state.SetAutoAsync(name, on).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = error;
            Update();
        });
    }

    /// <summary>Installed Steam games for the Add game dialog, read again so new installs show (reads files: call off the UI thread).</summary>
    /// <returns>The games.</returns>
    public IReadOnlyList<SteamGame> SteamGames()
    {
        _library.Refresh();
        return _library.InstalledGames();
    }

    /// <summary>Executables of a Steam game, most likely first (reads files: call off the UI thread).</summary>
    /// <param name="game">The game.</param>
    /// <returns>Full paths.</returns>
    public IReadOnlyList<string> ExecutablesOf(SteamGame game) => _library.Executables(game);

    /// <summary>
    /// Adds a game by its exe: a new profile from <see cref="GameProfiles.Template"/>, saved by the service, with
    /// "Optimize automatically" on, then opens its settings. An exe that already has a saved profile opens that one.
    /// Call on the UI thread.
    /// </summary>
    /// <param name="path">The exe's path.</param>
    /// <returns>The profile's name, or null when it failed (see <see cref="ErrorText"/>).</returns>
    public async Task<string?> AddExecutableAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var exe = Path.GetFileName(path.Replace('\\', '/'));
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.Length <= 4)
        {
            ErrorText = "Pick the game's .exe file.";
            return null;
        }

        if (_state.Profiles.FirstOrDefault(p => p.Source == "saved" && p.Executables.Any(e => SameExe(e, exe))) is { } existing)
        {
            Open(existing.Name);
            return existing.Name;
        }

        GameInfo? info = null;
        await _background(() => info = FindSafe([exe])).ConfigureAwait(false);
        var taken = _state.Profiles.Select(p => p.Name).ToList();
        Profile? profile = null;
        var error = await _state.TryAsync(async c =>
        {
            var template = await c.GetProfileAsync(GameProfiles.Template).ConfigureAwait(false);
            profile = GameProfiles.NewFor(template, exe, info?.Name, taken);
            _state.UseProfiles(await c.SaveProfileAsync(profile).ConfigureAwait(false));
        }).ConfigureAwait(false);
        if (error is not null || profile is null)
        {
            _state.Post(() => ErrorText = error);
            return null;
        }

        var name = profile.Name;
        var autoError = await _state.OnUiAsync(() =>
        {
            _info[name] = info;
            _asked.Add(name);
            return _state.SetAutoAsync(name, true);
        }).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = autoError;
            Update();
            Open(name);
        });
        return name;
    }

    /// <summary>Opens Game settings for a profile; unknown names are ignored.</summary>
    /// <param name="name">Profile name.</param>
    public void Open(string name)
    {
        if (Games.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } card)
        {
            return;
        }

        var settings = new GameSettingsViewModel(_state, card.Name, card.Title, card.Art, Open, Back);
        Settings = settings;
        _ = settings.LoadAsync();
    }

    /// <summary>
    /// Opens Game settings for a profile, now or as soon as the list has it (a jump list entry can start the app
    /// before the profiles load). A later call replaces a pending one.
    /// </summary>
    /// <param name="name">Profile name.</param>
    public void OpenWhenLoaded(string name)
    {
        _pendingOpen = name;
        OpenPending();
    }

    private void OpenPending()
    {
        if (_pendingOpen is { } name && Games.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _pendingOpen = null;
            Open(name);
        }
    }

    /// <summary>Back to the list.</summary>
    public void Back() => Settings = null;

    /// <summary>A profile's executable (a name or a <c>*</c> pattern, as the service matches them) covers this exe.</summary>
    private static bool SameExe(string pattern, string exe) => ProcessNamePattern.Matches(pattern, exe);

    private static string? TitleFrom(string? description) =>
        description is not null && description.EndsWith(MadeInApp, StringComparison.Ordinal) ? description[..^MadeInApp.Length] : null;

    private GameInfo? FindSafe(IReadOnlyList<string> executables)
    {
        try
        {
            return _library.Find(executables);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Missing art never blocks anything (ui-design.md "Game art").
            return null;
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Profiles) or nameof(AppState.Status))
        {
            Update();
        }
    }

    private void Update()
    {
        var status = _state.Status;
        foreach (var profile in _state.Profiles.Where(p => _asked.Add(p.Name)))
        {
            var name = profile.Name;
            var exes = profile.Executables;
            _ = _background(() =>
            {
                var info = FindSafe(exes);
                _state.Post(() =>
                {
                    _info[name] = info;
                    Update();
                });
            });
        }

        var games = _state.Profiles
            .Select(p =>
            {
                var info = _info.GetValueOrDefault(p.Name);
                var title = info?.Name ?? TitleFrom(p.Description) ?? (p.Executables.Count > 0 ? Path.GetFileNameWithoutExtension(p.Executables[0]) : p.Name);
                var playing = status is { State: WatchState.Active } && string.Equals(status.ActiveProfile, p.Name, StringComparison.OrdinalIgnoreCase);
                return new GameCard(p.Name, title, p.Source == "saved", _state.IsAuto(p.Name), playing, p.Fits, p.Problem, info?.Art ?? GameArt.None);
            })
            .OrderBy(g => g.IsSaved ? 0 : 1)
            .ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!games.SequenceEqual(Games))
        {
            Games = games;
            OpenPending();
            OnPropertyChanged(nameof(IsEmpty));
        }

        Featured = games.FirstOrDefault(g => g.IsPlaying) ?? games.FirstOrDefault(g => g.IsAuto && g.Art.Hero is not null);
    }
}
