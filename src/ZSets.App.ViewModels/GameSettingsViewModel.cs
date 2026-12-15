using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Core.Policies;
using ZSets.Core.Topology;

namespace ZSets.App.ViewModels;

/// <summary>
/// Game settings: one profile in plain words (ui-design.md "Plain words"; docs/plans/0017-app.md part 3). Every setting
/// maps 1:1 to the profile; everything the page does not show (launchers, SkipFirstCore, background rules) is kept.
/// Shipped profiles are read-only and offer Duplicate.
/// </summary>
public sealed class GameSettingsViewModel : ObservableObject
{
    /// <summary>Most efficiency core groups offered (ui-design.md: "0 to 3 efficiency core groups").</summary>
    public const int MostEfficiencyGroups = 3;

    /// <summary>The zSets power plan "Boost while playing" turns on (ADR-0020).</summary>
    public const string BoostPlan = "boost";

    private readonly AppState _state;
    private readonly Action<string> _open;
    private readonly Action _close;
    private Profile? _original;
    private string _originalJson = "";
    private PowerRules _boostPower = new() { Mode = PowerMode.Session, Plan = BoostPlan };
    private bool _isLoaded;
    private int _modeIndex;
    private bool _hyperThreading = true;
    private double _efficiencyGroups;
    private bool _includeLauncher = true;
    private bool _boost;
    private string _appsToLeaveAlone = "";
    private string? _previewText;
    private string? _errorText;
    private string? _notice;

    /// <summary>Creates the view model; call <see cref="LoadAsync"/> next.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="name">Profile name.</param>
    /// <param name="title">The game's name.</param>
    /// <param name="art">The game's art.</param>
    /// <param name="open">Opens another profile (after Duplicate).</param>
    /// <param name="close">Goes back to the list (after Delete).</param>
    public GameSettingsViewModel(AppState state, string name, string title, GameArt art, Action<string> open, Action close)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(close);
        _state = state;
        _open = open;
        _close = close;
        Name = name;
        Title = title;
        Art = art;
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanEdit && IsDirty);
        PreviewCommand = new AsyncRelayCommand(PreviewAsync, () => IsLoaded);
        DuplicateCommand = new AsyncRelayCommand(DuplicateAsync, () => IsLoaded);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => CanEdit);
        ResetCommand = new RelayCommand(Reset, () => CanEdit);
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Profile name.</summary>
    public string Name { get; }

    /// <summary>The game's name.</summary>
    public string Title { get; }

    /// <summary>The game's art.</summary>
    public GameArt Art { get; }

    /// <summary>The profile was read from the service.</summary>
    public bool IsLoaded
    {
        get => _isLoaded;
        private set
        {
            if (SetProperty(ref _isLoaded, value))
            {
                OnPropertyChanged(nameof(CanEdit));
                OnPropertyChanged(nameof(IsShipped));
                Refresh();
            }
        }
    }

    /// <summary>A profile that comes with zSets: read-only, Duplicate makes an editable copy.</summary>
    public bool IsShipped => _state.Profiles.FirstOrDefault(p => string.Equals(p.Name, Name, StringComparison.OrdinalIgnoreCase))?.Source != "saved";

    /// <summary>The settings can be changed.</summary>
    public bool CanEdit => IsLoaded && !IsShipped;

    /// <summary>"Optimize automatically": the service looks after this game now.</summary>
    public bool IsAuto => _state.IsAuto(Name);

    /// <summary>Optimization mode: 0 Game on performance cores, 1 Quiet background apps, 2 Both.</summary>
    public int ModeIndex { get => _modeIndex; set => Edit(ref _modeIndex, Math.Clamp(value, 0, 2)); }

    /// <summary>Use both threads of each performance core.</summary>
    public bool HyperThreading { get => _hyperThreading; set => Edit(ref _hyperThreading, value); }

    /// <summary>Efficiency core groups added to the game (a double for <c>NumberBox</c>), 0 to <see cref="MaxEfficiencyGroups"/>.</summary>
    public double EfficiencyGroups
    {
        get => _efficiencyGroups;
        set => Edit(ref _efficiencyGroups, double.IsNaN(value) ? 0 : Math.Clamp(Math.Round(value), 0, MaxEfficiencyGroups));
    }

    /// <summary>Efficiency core groups this CPU has, at most <see cref="MostEfficiencyGroups"/>; 0 on a CPU without them.</summary>
    public int MaxEfficiencyGroups
    {
        get
        {
            if (_state.Topology is not { } snapshot)
            {
                return MostEfficiencyGroups;
            }

            var cpu = TopologyBuilder.Build(snapshot);
            var kinds = cpu.Cores.ToDictionary(c => c.Number, c => c.Kind);
            var groups = cpu.Clusters.Count(c => c.CoreNumbers.Count > 0 && c.CoreNumbers.All(n => kinds.GetValueOrDefault(n) == CoreKind.Efficiency));
            return Math.Min(MostEfficiencyGroups, groups);
        }
    }

    /// <summary>Include the launcher and helpers (game chain).</summary>
    public bool IncludeLauncher { get => _includeLauncher; set => Edit(ref _includeLauncher, value); }

    /// <summary>Boost while playing: the session power plan.</summary>
    public bool BoostWhilePlaying { get => _boost; set => Edit(ref _boost, value); }

    /// <summary>Apps to leave alone, one per line (commas work too).</summary>
    public string AppsToLeaveAlone { get => _appsToLeaveAlone; set => Edit(ref _appsToLeaveAlone, value ?? ""); }

    /// <summary>Something changed since the last load or save.</summary>
    public bool IsDirty => IsLoaded && ProfileJson.Serialize(Edited()) != _originalJson;

    /// <summary>The profile file as it would be saved.</summary>
    public string ProfileText => IsLoaded ? ProfileJson.Serialize(Edited()) : "";

    /// <summary>The dry run of the settings, as <c>zsets plan</c> prints it.</summary>
    public string? PreviewText { get => _previewText; private set => SetProperty(ref _previewText, value); }

    /// <summary>The last failed call, in the service's words, or null.</summary>
    public string? ErrorText { get => _errorText; private set => SetProperty(ref _errorText, value); }

    /// <summary>The last success message, or null.</summary>
    public string? Notice { get => _notice; private set => SetProperty(ref _notice, value); }

    /// <summary>Checks the settings with a dry run, then saves them.</summary>
    public IAsyncRelayCommand SaveCommand { get; }

    /// <summary>Dry run of the settings against what runs now.</summary>
    public IAsyncRelayCommand PreviewCommand { get; }

    /// <summary>Saves an editable copy and opens it.</summary>
    public IAsyncRelayCommand DuplicateCommand { get; }

    /// <summary>Turns auto off, deletes the profile and goes back.</summary>
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>Drops unsaved edits.</summary>
    public IRelayCommand ResetCommand { get; }

    /// <summary>Reads the profile from the service.</summary>
    /// <returns>A task.</returns>
    public async Task LoadAsync()
    {
        Profile? profile = null;
        var error = await _state.TryAsync(async c => profile = await c.GetProfileAsync(Name).ConfigureAwait(false)).ConfigureAwait(false);
        _state.Post(() =>
        {
            if (profile is null)
            {
                ErrorText = error;
                return;
            }

            Take(profile);
            IsLoaded = true;
        });
    }

    /// <summary>Turns "Optimize automatically" on or off.</summary>
    /// <param name="on">On or off.</param>
    /// <returns>A task.</returns>
    public async Task SetAutoAsync(bool on)
    {
        var error = await _state.SetAutoAsync(Name, on).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = error;
            OnPropertyChanged(nameof(IsAuto));
        });
    }

    /// <summary>The profile with the page's settings.</summary>
    /// <returns>The edited profile.</returns>
    /// <exception cref="InvalidOperationException">Not loaded yet.</exception>
    public Profile Edited()
    {
        var original = _original ?? throw new InvalidOperationException("The profile is not loaded.");
        return original with
        {
            Policy = ModeIndex switch { 0 => PolicyKind.Game, 1 => PolicyKind.Inverse, _ => PolicyKind.InverseAndGame },
            GameCores = original.GameCores with
            {
                Smt = HyperThreading ? SmtUse.AllThreads : SmtUse.OneThreadPerCore,
                EfficiencyClusters = (int)EfficiencyGroups,
            },
            Chain = original.Chain with { Enabled = IncludeLauncher },
            Power = BoostWhilePlaying ? _boostPower : original.Power.Mode == PowerMode.Coexist ? original.Power : new PowerRules(),
            NeverTouch = ParseNames(AppsToLeaveAlone),
        };
    }

    private static List<string> ParseNames(string text) =>
        [.. text.Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    private void Take(Profile profile)
    {
        _original = profile;
        _originalJson = ProfileJson.Serialize(profile);
        _boostPower = profile.Power.Mode == PowerMode.Session ? profile.Power : new PowerRules { Mode = PowerMode.Session, Plan = BoostPlan };
        _modeIndex = profile.Policy switch { PolicyKind.Game => 0, PolicyKind.Inverse => 1, _ => 2 };
        _hyperThreading = profile.GameCores.Smt == SmtUse.AllThreads;
        _efficiencyGroups = profile.GameCores.EfficiencyClusters;
        _includeLauncher = profile.Chain.Enabled;
        _boost = profile.Power.Mode == PowerMode.Session;
        _appsToLeaveAlone = string.Join("\n", ParseNames(string.Join("\n", profile.NeverTouch)));

        // Compare edits with the cleaned-up form, so a messy list in the file does not look like an edit.
        _originalJson = ProfileJson.Serialize(Edited());
        OnPropertyChanged(string.Empty);
        Refresh();
    }

    private void Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value, name))
        {
            Notice = null;
            Refresh();
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ProfileText));
        SaveCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    private void Reset()
    {
        if (_original is { } original)
        {
            Take(original);
            Notice = null;
            ErrorText = null;
        }
    }

    private async Task PreviewAsync()
    {
        var profile = Edited();
        string? text = null;
        var error = await _state.TryAsync(async c => text = (await c.PlanProfileAsync(profile).ConfigureAwait(false)).Text).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = error;
            PreviewText = text ?? PreviewText;
        });
    }

    private async Task SaveAsync()
    {
        var profile = Edited();
        var error = await _state.TryAsync(async c =>
        {
            var preview = await c.PlanProfileAsync(profile).ConfigureAwait(false);
            _state.Post(() => PreviewText = preview.Text);
            _state.UseProfiles(await c.SaveProfileAsync(profile).ConfigureAwait(false));
        }).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = error;
            if (error is null)
            {
                _original = profile;
                _originalJson = ProfileJson.Serialize(profile);
                Notice = IsAuto
                    ? "Saved. zSets uses these settings the next time the game starts."
                    : "Saved. Turn on Optimize automatically to use it.";
                Refresh();
            }
        });
    }

    private async Task DuplicateAsync()
    {
        var copy = GameProfiles.CopyOf(_original!, _state.Profiles.Select(p => p.Name));
        var error = await _state.TryAsync(async c => _state.UseProfiles(await c.SaveProfileAsync(copy).ConfigureAwait(false))).ConfigureAwait(false);
        _state.Post(() =>
        {
            ErrorText = error;
            if (error is null)
            {
                _open(copy.Name);
            }
        });
    }

    private async Task DeleteAsync()
    {
        var wasAuto = await _state.OnUiAsync(() => Task.FromResult(IsAuto)).ConfigureAwait(false);
        var error = await _state.OnUiAsync(() => _state.SetAutoAsync(Name, false)).ConfigureAwait(false);
        if (error is null)
        {
            error = await _state.TryAsync(async c => _state.UseProfiles(await c.DeleteProfileAsync(Name).ConfigureAwait(false))).ConfigureAwait(false);
            if (error is not null && wasAuto)
            {
                // The profile stays: so does Optimize automatically.
                _ = await _state.OnUiAsync(() => _state.SetAutoAsync(Name, true)).ConfigureAwait(false);
            }
        }

        _state.Post(() =>
        {
            ErrorText = error;
            if (error is null)
            {
                _close();
            }
        });
    }

    /// <summary>Stops listening to the store; the page is gone.</summary>
    public void Detach() => _state.PropertyChanged -= OnStateChanged;

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Status):
                OnPropertyChanged(nameof(IsAuto));
                break;
            case nameof(AppState.Profiles):
                OnPropertyChanged(nameof(IsShipped));
                OnPropertyChanged(nameof(CanEdit));
                Refresh();
                break;
            case nameof(AppState.Topology):
                OnPropertyChanged(nameof(MaxEfficiencyGroups));
                break;
        }
    }
}
