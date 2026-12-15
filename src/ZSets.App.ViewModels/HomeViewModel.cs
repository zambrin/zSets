using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>Severity of the Home status bar; maps 1:1 to WinUI's <c>InfoBarSeverity</c>.</summary>
public enum StatusSeverity
{
    /// <summary>Neutral.</summary>
    Informational,

    /// <summary>A game is optimized.</summary>
    Success,

    /// <summary>Paused, or the service needs an update.</summary>
    Warning,

    /// <summary>The service is missing or not reachable.</summary>
    Error,
}

/// <summary>How much history the CPU chart shows.</summary>
public enum ChartWindow
{
    /// <summary>The last minute.</summary>
    Minute,

    /// <summary>The last ten minutes.</summary>
    TenMinutes,

    /// <summary>Everything kept (up to an hour).</summary>
    Session,
}

/// <summary>Home: what zSets is doing now (ui-design.md "Screens").</summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly AppState _state;
    private StatusSeverity _bannerSeverity;
    private string _bannerTitle = "";
    private string _bannerMessage = "";
    private bool _isGameActive;
    private bool _isPaused;
    private string _nowPlayingTitle = "";
    private string _nowPlayingDetail = "";
    private string? _errorText;
    private string? _commandError;
    private IReadOnlyList<CoreGroup> _coreGroups = [];
    private IReadOnlyList<double> _chartPoints = [];
    private ChartWindow _chartWindow = ChartWindow.Minute;
    private double _cpuNow;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    public HomeViewModel(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        PauseCommand = new AsyncRelayCommand(() => RunAsync(c => c.PauseAsync()));
        ResumeCommand = new AsyncRelayCommand(() => RunAsync(c => c.ResumeAsync()));
        RestoreNowCommand = new AsyncRelayCommand(() => RunAsync(c => c.RestoreNowAsync()));
        _state.PropertyChanged += OnStateChanged;
        UpdateStatus();
        UpdateCores();
        UpdateChart();
    }

    /// <summary>Status bar severity.</summary>
    public StatusSeverity BannerSeverity { get => _bannerSeverity; private set => SetProperty(ref _bannerSeverity, value); }

    /// <summary>Status bar title.</summary>
    public string BannerTitle { get => _bannerTitle; private set => SetProperty(ref _bannerTitle, value); }

    /// <summary>Status bar message.</summary>
    public string BannerMessage { get => _bannerMessage; private set => SetProperty(ref _bannerMessage, value); }

    /// <summary>A game is running and optimized: shows the Now playing card.</summary>
    public bool IsGameActive { get => _isGameActive; private set => SetProperty(ref _isGameActive, value); }

    /// <summary>The user paused zSets.</summary>
    public bool IsPaused { get => _isPaused; private set => SetProperty(ref _isPaused, value); }

    /// <summary>Now playing: the profile.</summary>
    public string NowPlayingTitle { get => _nowPlayingTitle; private set => SetProperty(ref _nowPlayingTitle, value); }

    /// <summary>Now playing: processes and since when.</summary>
    public string NowPlayingDetail { get => _nowPlayingDetail; private set => SetProperty(ref _nowPlayingDetail, value); }

    /// <summary>The last failed command, in the service's words, or null.</summary>
    public string? ErrorText { get => _errorText; private set => SetProperty(ref _errorText, value); }

    /// <summary>The core map.</summary>
    public IReadOnlyList<CoreGroup> CoreGroups { get => _coreGroups; private set => SetProperty(ref _coreGroups, value); }

    /// <summary>Total CPU load for the chart, oldest first.</summary>
    public IReadOnlyList<double> ChartPoints { get => _chartPoints; private set => SetProperty(ref _chartPoints, value); }

    /// <summary>Total CPU load now.</summary>
    public double CpuNow { get => _cpuNow; private set => SetProperty(ref _cpuNow, value); }

    /// <summary>How much history the chart shows.</summary>
    public ChartWindow ChartWindow
    {
        get => _chartWindow;
        set
        {
            if (SetProperty(ref _chartWindow, value))
            {
                UpdateChart();
            }
        }
    }

    /// <summary>Pauses zSets: everything is undone until resumed.</summary>
    public IAsyncRelayCommand PauseCommand { get; }

    /// <summary>Resumes.</summary>
    public IAsyncRelayCommand ResumeCommand { get; }

    /// <summary>Undoes the running game's session now.</summary>
    public IAsyncRelayCommand RestoreNowCommand { get; }

    private async Task RunAsync(Func<IZSetsClient, Task<ServiceStatus>> call)
    {
        var ticket = _state.BeginCommand();
        string? error = null;
        try
        {
            _state.ApplyStatus(await call(_state.Client).ConfigureAwait(false), ticket);
        }
        catch (Exception ex) when (ex is ServiceRpcException or IOException or TimeoutException)
        {
            error = ex.Message;
        }

        _state.Post(() =>
        {
            _commandError = error;
            ErrorText = _commandError ?? _state.LastError;
        });
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.TotalHistory):
                UpdateChart();
                UpdateCores();
                break;
            case nameof(AppState.Loads):
                break;
            case nameof(AppState.Topology) or nameof(AppState.GameCpuSetIds) or nameof(AppState.AppCpuSetIds):
                UpdateCores();
                break;
            default:
                UpdateStatus();
                break;
        }
    }

    private void UpdateStatus()
    {
        var status = _state.Status;
        IsPaused = _state.Connection == ConnectionState.Connected && status?.State == WatchState.Paused;
        IsGameActive = _state.Connection == ConnectionState.Connected && status is { State: WatchState.Active, ActiveProfile: not null };
        NowPlayingTitle = IsGameActive ? status!.ActiveProfile! : "";
        NowPlayingDetail = IsGameActive ? Detail(status!) : "";
        ErrorText = _commandError ?? _state.LastError;
        (BannerSeverity, BannerTitle, BannerMessage) = Banner(status);
    }

    private (StatusSeverity, string, string) Banner(ServiceStatus? status)
    {
        if (_state.ServiceMissing)
        {
            return (StatusSeverity.Error, "The zSets service is not installed", "Install it to let zSets look after your games.");
        }

        if (!_state.HasConnected && _state.Connection == ConnectionState.Unreachable)
        {
            return (StatusSeverity.Warning, "The zSets service is not answering", "It may still be starting. zSets keeps trying.");
        }

        if (_state.Connection != ConnectionState.Connected || status is null)
        {
            return _state.HasConnected
                ? (StatusSeverity.Error, "The zSets service is not reachable", "zSets keeps trying. Settings can repair the service.")
                : (StatusSeverity.Informational, "Connecting to the zSets service", "");
        }

        if (_state.ServiceIsOld)
        {
            return (StatusSeverity.Warning, "Update the zSets service", "The service is older than the app. Settings can repair it with this version.");
        }

        return status.State switch
        {
            WatchState.Paused => (StatusSeverity.Warning, "Paused", "zSets changes nothing until you resume."),
            WatchState.Active when status.ActiveProfile is { } profile => (StatusSeverity.Success, $"Optimizing {profile}", "Your game is on its cores. Everything is undone when it exits."),
            _ when status.Profiles.Count == 0 => (StatusSeverity.Informational, "No game is set to Auto", "Turn on Auto for a game on the Games page."),
            _ => (StatusSeverity.Informational, "Ready", status.Profiles.Count == 1 ? "Waiting for 1 game set to Auto." : $"Waiting for {status.Profiles.Count} games set to Auto."),
        };
    }

    private static string Detail(ServiceStatus status)
    {
        var names = string.Join(", ", status.GameProcesses.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        return status.ActiveSinceUtc is { } since
            ? string.Create(CultureInfo.CurrentCulture, $"{names}, since {since.ToLocalTime():t}")
            : names;
    }

    private void UpdateCores() =>
        CoreGroups = _state.Topology is { } topology ? CoreMap.Build(topology, _state.Loads, _state.GameCpuSetIds, _state.AppCpuSetIds) : [];

    private void UpdateChart()
    {
        var history = _state.TotalHistory;
        var take = ChartWindow switch
        {
            ChartWindow.Minute => 60,
            ChartWindow.TenMinutes => 600,
            _ => AppState.HistoryLength,
        };
        ChartPoints = [.. history.Skip(Math.Max(0, history.Count - take))];
        CpuNow = history.Count > 0 ? history[^1] : 0;
    }
}
