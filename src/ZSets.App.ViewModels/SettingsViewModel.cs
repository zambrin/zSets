using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Client;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>Settings: the app and the service (ui-design.md "Screens"), with start-up, notifications and the badge.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppState _state;
    private readonly AppSettingsStore _store;
    private readonly IServiceInstaller _installer;
    private readonly StartWithWindows _startup;
    private bool _startWithWindows;
    private string? _startupError;
    private string _serviceState = "";
    private string _serviceDetail = "";
    private string _processorName = "";
    private string _processorDetail = "";
    private string? _repairText;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    /// <param name="store">Where the app's own settings live.</param>
    /// <param name="installer">Runs the elevated service install.</param>
    /// <param name="startup">The start-with-Windows value.</param>
    /// <param name="appVersion">The app's version.</param>
    /// <param name="runningElevated">The app runs as administrator, where Windows shows none of its notifications.</param>
    public SettingsViewModel(AppState state, AppSettingsStore store, IServiceInstaller installer, StartWithWindows startup, string appVersion, bool runningElevated = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(startup);
        _state = state;
        _store = store;
        _installer = installer;
        _startup = startup;
        _startWithWindows = startup.IsOn;
        if (_startWithWindows && !store.Current.StartupAsked)
        {
            // Turned on before (an older version or by hand): nothing to ask.
            _ = store.Update(s => s with { StartupAsked = true });
        }

        _store.Changed += (_, _) => OnSettingsChanged();
        AppVersion = appVersion;
        NotificationsNote = runningElevated
            ? "Windows does not show notifications from apps run as administrator. Choose Exit in the zSets tray menu, then open zSets again from Start or Explorer."
            : null;
        RepairCommand = new AsyncRelayCommand(RepairAsync);
        _state.PropertyChanged += OnStateChanged;
        Update();
    }

    /// <summary>Raised when the theme changes, so the window can apply it.</summary>
    public event EventHandler<AppTheme>? ThemeChanged;

    /// <summary>The app's version.</summary>
    public string AppVersion { get; }

    /// <summary>Running, paused, not reachable, not installed.</summary>
    public string ServiceState { get => _serviceState; private set => SetProperty(ref _serviceState, value); }

    /// <summary>Version, protocol and process detection.</summary>
    public string ServiceDetail { get => _serviceDetail; private set => SetProperty(ref _serviceDetail, value); }

    /// <summary>The CPU's name.</summary>
    public string ProcessorName { get => _processorName; private set => SetProperty(ref _processorName, value); }

    /// <summary>Cores and threads in plain words.</summary>
    public string ProcessorDetail { get => _processorDetail; private set => SetProperty(ref _processorDetail, value); }

    /// <summary>The result of the last repair, or null.</summary>
    public string? RepairText { get => _repairText; private set => SetProperty(ref _repairText, value); }

    /// <summary>The colour theme; saved on change.</summary>
    public AppTheme Theme
    {
        get => _store.Current.Theme;
        set
        {
            if (Theme == value)
            {
                return;
            }

            _ = _store.Update(s => s with { Theme = value });
            ThemeChanged?.Invoke(this, value);
        }
    }

    /// <summary>Start zSets in the tray at sign-in.</summary>
    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows)
            {
                return;
            }

            if (_startup.Set(value))
            {
                StartupError = null;
                SetProperty(ref _startWithWindows, value);
            }
            else
            {
                StartupError = "Windows did not let zSets change its start-up setting.";

                // The switch already moved: tell it to read the real value back.
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Why the start-up setting could not change, or null.</summary>
    public string? StartupError { get => _startupError; private set => SetProperty(ref _startupError, value); }

    /// <summary>Why notifications cannot show right now, or null when they can.</summary>
    public string? NotificationsNote { get; }

    /// <summary>Notify when a game is optimized and when it ends.</summary>
    public bool Notifications
    {
        get => _store.Current.Notifications;
        set => _ = _store.Update(s => s with { Notifications = value });
    }

    /// <summary>Show a badge on the taskbar button while a game is optimized.</summary>
    public bool TaskbarBadge
    {
        get => _store.Current.TaskbarBadge;
        set => _ = _store.Update(s => s with { TaskbarBadge = value });
    }

    /// <summary>First run: the window asks once whether zSets starts with Windows (opt-in).</summary>
    public bool ShouldAskStartup => !_store.Current.StartupAsked;

    /// <summary>Takes the answer to the first-run question.</summary>
    /// <param name="on">Start with Windows.</param>
    public void AnswerStartup(bool on)
    {
        StartWithWindows = on;
        if (StartWithWindows == on)
        {
            // A yes that Windows refused is asked again next time rather than silently lost.
            _ = _store.Update(s => s with { StartupAsked = true });
        }
    }

    /// <summary><see cref="Theme"/> as an index for a combo box (System, Light, Dark).</summary>
    public int ThemeIndex
    {
        get => (int)Theme;
        set
        {
            if (Enum.IsDefined((AppTheme)value))
            {
                Theme = (AppTheme)value;
            }
        }
    }

    /// <summary>Reinstalls the service with this app's zsets.exe, keeping its profiles (one UAC prompt).</summary>
    public IAsyncRelayCommand RepairCommand { get; }

    private async Task RepairAsync()
    {
        var result = await _installer.InstallAsync([]).ConfigureAwait(false);
        _state.Post(() => RepairText = result.Outcome switch
        {
            ServiceInstallOutcome.Done => "The service was repaired.",
            ServiceInstallOutcome.Cancelled => "Repair was cancelled.",
            ServiceInstallOutcome.NotFound => "zsets.exe was not found next to the app. Reinstall zSets.",
            _ => $"Repair failed: {result.Message}",
        });
    }

    private void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(ThemeIndex));
        OnPropertyChanged(nameof(Notifications));
        OnPropertyChanged(nameof(TaskbarBadge));
        OnPropertyChanged(nameof(ShouldAskStartup));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(AppState.Loads) or nameof(AppState.TotalHistory)))
        {
            Update();
        }
    }

    private void Update()
    {
        ServiceState = _state.Connection switch
        {
            ConnectionState.Connected => _state.Status?.State == WatchState.Paused ? "Running, paused" : "Running",
            _ when _state.ServiceMissing => "Not installed",
            ConnectionState.Unreachable when !_state.HasConnected => "Not answering",
            ConnectionState.Unreachable => "Not reachable",
            _ => "Connecting",
        };
        ServiceDetail = _state.Connection == ConnectionState.Connected && _state.Hello is { } hello
            ? $"Version {hello.ServiceVersion}, protocol {hello.Protocol}, detection {_state.Status?.Detection}"
            : "";
        if (_state.Topology is { } topology)
        {
            ProcessorName = topology.ProcessorName;
            ProcessorDetail = Describe(TopologyBuilder.Build(topology));
        }
    }

    private static string Describe(CpuTopology cpu)
    {
        var threads = cpu.Cores.Sum(c => c.LogicalProcessors.Count);
        int Count(CoreKind kind) => cpu.Cores.Count(c => c.Kind == kind);
        if (Count(CoreKind.Uniform) == cpu.Cores.Count)
        {
            return $"{cpu.Cores.Count} cores, {threads} threads";
        }

        var parts = new List<string>();
        if (Count(CoreKind.Performance) is > 0 and var p)
        {
            parts.Add($"{p} performance cores");
        }

        if (Count(CoreKind.Intermediate) is > 0 and var m)
        {
            parts.Add($"{m} middle cores");
        }

        if (Count(CoreKind.Efficiency) is > 0 and var e)
        {
            parts.Add($"{e} efficiency cores");
        }

        parts.Add($"{threads} threads");
        return string.Join(", ", parts);
    }
}
