using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Client;

namespace ZSets.App.ViewModels;

/// <summary>The first-run screen shown when the service is missing (ui-design.md "Tray, notifications and start-up").</summary>
public sealed class OnboardingViewModel : ObservableObject
{
    /// <summary>The profile the first install enables.</summary>
    public const string DefaultProfile = "cs2-game-power";

    private readonly AppState _state;
    private readonly IServiceInstaller _installer;
    private string? _message;
    private bool _installed;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="installer">Runs the elevated service install.</param>
    public OnboardingViewModel(AppState state, IServiceInstaller installer)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(installer);
        _state = state;
        _installer = installer;
        InstallCommand = new AsyncRelayCommand(InstallAsync);
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Raised once the service answers, so the view closes the dialog.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Title.</summary>
    public string Title { get; } = "Install the zSets service";

    /// <summary>What the service does.</summary>
    public string WhatItDoes { get; } =
        "zSets needs a small Windows service to change anything. When a game you set to Auto starts, it keeps the game on " +
        "the fast cores and moves background apps out of its way, then undoes everything when the game exits.";

    /// <summary>What it never does.</summary>
    public string NeverDoes { get; } =
        "It uses the documented Windows CPU Sets API only. It never reads or writes game memory, never injects code and " +
        "never installs a driver, so it does not look like a cheat.";

    /// <summary>Why Windows asks for permission.</summary>
    public string Elevation { get; } = "Windows asks once for administrator permission to install the service. The app itself runs without it.";

    /// <summary>The install's result, or null before the first try.</summary>
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    /// <summary>The install finished; waiting for the service to answer.</summary>
    public bool Installed { get => _installed; private set => SetProperty(ref _installed, value); }

    /// <summary>Installs the service with <see cref="DefaultProfile"/>.</summary>
    public IAsyncRelayCommand InstallCommand { get; }

    private async Task InstallAsync()
    {
        var result = await _installer.InstallAsync([DefaultProfile]).ConfigureAwait(false);
        _state.Post(() =>
        {
            Installed = result.Outcome == ServiceInstallOutcome.Done;
            Message = result.Outcome switch
            {
                ServiceInstallOutcome.Done => "Installed. Connecting to the service…",
                ServiceInstallOutcome.Cancelled => "Installation was cancelled. zSets needs its service to change anything.",
                ServiceInstallOutcome.NotFound => "zsets.exe was not found next to the app. Reinstall zSets.",
                _ => $"Installation failed: {result.Message}",
            };
        });
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Connection) && _state.Connection == ConnectionState.Connected)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
