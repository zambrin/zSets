using CommunityToolkit.Mvvm.ComponentModel;
using ZSets.Client;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.App.ViewModels;

/// <summary>
/// The one store of the app (ui-design.md "MVVM and state"): the latest status, topology, profiles and load samples.
/// Only this class listens to the client; view models listen to it. Every change runs through the UI dispatcher.
/// </summary>
public sealed class AppState : ObservableObject
{
    /// <summary>How many total-load samples are kept: one hour at one sample a second.</summary>
    public const int HistoryLength = 3600;

    private readonly IUiDispatcher _ui;
    private readonly List<double> _history = [];
    private readonly Dictionary<LogicalProcessorRef, double> _loads = [];
    private ConnectionState _connection = ConnectionState.Stopped;
    private bool _hasConnected;
    private ServiceStatus? _status;
    private HelloResult? _hello;
    private TopologySnapshot? _topology;
    private IReadOnlyList<ProfileSummary> _profiles = [];
    private IReadOnlySet<uint> _gameCpuSetIds = new HashSet<uint>();
    private string? _lastError;
    private int _gameCoresRequest;

    /// <summary>Creates the store.</summary>
    /// <param name="client">The service client.</param>
    /// <param name="ui">Runs work on the UI thread.</param>
    public AppState(IZSetsClient client, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(ui);
        Client = client;
        _ui = ui;
    }

    /// <summary>The service client, for view model commands.</summary>
    public IZSetsClient Client { get; }

    /// <summary>Whether the service is reachable.</summary>
    public ConnectionState Connection
    {
        get => _connection;
        private set
        {
            if (SetProperty(ref _connection, value))
            {
                OnPropertyChanged(nameof(ServiceMissing));
            }
        }
    }

    /// <summary>Whether the app reached the service at least once since it started.</summary>
    public bool HasConnected
    {
        get => _hasConnected;
        private set
        {
            if (SetProperty(ref _hasConnected, value))
            {
                OnPropertyChanged(nameof(ServiceMissing));
            }
        }
    }

    /// <summary>The service was never reached: most likely not installed (first run).</summary>
    public bool ServiceMissing => !HasConnected && Connection == ConnectionState.Unreachable;

    /// <summary>The service speaks a protocol older than v2: Home asks for an update.</summary>
    public bool ServiceIsOld => Hello is { Protocol: < 2 };

    /// <summary>The newest status.</summary>
    public ServiceStatus? Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(AppCpuSetIds));
            }
        }
    }

    /// <summary>What the service answered to <c>hello</c>.</summary>
    public HelloResult? Hello
    {
        get => _hello;
        private set
        {
            if (SetProperty(ref _hello, value))
            {
                OnPropertyChanged(nameof(ServiceIsOld));
            }
        }
    }

    /// <summary>The CPU as the service read it (null until loaded, or with an old service).</summary>
    public TopologySnapshot? Topology { get => _topology; private set => SetProperty(ref _topology, value); }

    /// <summary>Shipped and saved profiles.</summary>
    public IReadOnlyList<ProfileSummary> Profiles { get => _profiles; private set => SetProperty(ref _profiles, value); }

    /// <summary>CPU Set ids the running game is kept on; empty when no game runs.</summary>
    public IReadOnlySet<uint> GameCpuSetIds { get => _gameCpuSetIds; private set => SetProperty(ref _gameCpuSetIds, value); }

    /// <summary>CPU Set ids of enabled Process Sets rules.</summary>
    public IReadOnlySet<uint> AppCpuSetIds =>
        Status?.ProcessSets?.Rules.Where(r => r.Rule.Enabled).SelectMany(r => r.CpuSetIds).ToHashSet() ?? [];

    /// <summary>The last call that failed, in the service's words.</summary>
    public string? LastError { get => _lastError; set => SetProperty(ref _lastError, value); }

    /// <summary>Latest load per logical processor.</summary>
    public IReadOnlyDictionary<LogicalProcessorRef, double> Loads => _loads;

    /// <summary>Average load of all processors, one value a sample, oldest first, at most <see cref="HistoryLength"/>.</summary>
    public IReadOnlyList<double> TotalHistory => _history;

    /// <summary>Listens to the client and starts its event loop.</summary>
    public void Start()
    {
        Client.ConnectionChanged += (_, state) => _ui.Post(() =>
        {
            Connection = state;
            if (state == ConnectionState.Connected)
            {
                HasConnected = true;
            }
        });
        Client.EventReceived += (_, n) => _ui.Post(() => OnEvent(n));
        Client.Start();
    }

    /// <summary>Runs work on the UI thread.</summary>
    /// <param name="action">The work.</param>
    public void Post(Action action) => _ui.Post(action);

    /// <summary>Takes a status a command returned.</summary>
    /// <param name="status">The status.</param>
    public void ApplyStatus(ServiceStatus status) => _ui.Post(() => SetStatus(status, refreshGame: false));

    /// <summary>Adds a load sample (from the sampler's thread).</summary>
    /// <param name="sample">Load per logical processor.</param>
    public void AddLoad(IReadOnlyList<ProcessorLoad> sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (sample.Count == 0)
        {
            return;
        }

        _ui.Post(() =>
        {
            foreach (var load in sample)
            {
                _loads[load.Processor] = load.Percent;
            }

            _history.Add(sample.Average(l => l.Percent));
            if (_history.Count > HistoryLength)
            {
                _history.RemoveRange(0, _history.Count - HistoryLength);
            }

            OnPropertyChanged(nameof(Loads));
            OnPropertyChanged(nameof(TotalHistory));
        });
    }

    private void OnEvent(EventNotification n)
    {
        var kind = n.Event.Kind;
        if (kind == "connected")
        {
            Hello = Client.Hello;
            _ = LoadAsync();
        }
        else if (kind is ServiceEventKinds.ProfilesChanged or ServiceEventKinds.ProfileSaved or ServiceEventKinds.ProfileDeleted)
        {
            _ = ReloadProfilesAsync();
        }

        SetStatus(n.Status, refreshGame: kind is ServiceEventKinds.Applied or "connected");
    }

    private void SetStatus(ServiceStatus status, bool refreshGame)
    {
        var previous = Status;
        Status = status;
        var active = status is { State: WatchState.Active, ActiveProfile: not null };
        if (!active)
        {
            Interlocked.Increment(ref _gameCoresRequest);
            if (GameCpuSetIds.Count > 0)
            {
                GameCpuSetIds = new HashSet<uint>();
            }
        }
        else if (refreshGame || previous?.State != WatchState.Active || previous.ActiveProfile != status.ActiveProfile)
        {
            _ = LoadGameCoresAsync(status.ActiveProfile!);
        }
    }

    private async Task LoadAsync()
    {
        if (ServiceIsOld)
        {
            return;
        }

        await Guard(async () =>
        {
            var topology = await Client.GetTopologyAsync().ConfigureAwait(false);
            _ui.Post(() => Topology = topology);
        }).ConfigureAwait(false);
        await ReloadProfilesAsync().ConfigureAwait(false);
    }

    private Task ReloadProfilesAsync() => ServiceIsOld
        ? Task.CompletedTask
        : Guard(async () =>
        {
            var profiles = await Client.ListProfilesAsync().ConfigureAwait(false);
            _ui.Post(() => Profiles = profiles);
        });

    /// <summary>Asks the service which cores the game's profile gives it (a dry run of the profile).</summary>
    private Task LoadGameCoresAsync(string profile)
    {
        if (ServiceIsOld)
        {
            return Task.CompletedTask;
        }

        var request = Interlocked.Increment(ref _gameCoresRequest);
        return Guard(async () =>
        {
            var preview = await Client.PlanProfileAsync(await Client.GetProfileAsync(profile).ConfigureAwait(false)).ConfigureAwait(false);
            _ui.Post(() =>
            {
                // A newer request (or a restore) wins over an answer that arrives late.
                if (request == Volatile.Read(ref _gameCoresRequest))
                {
                    GameCpuSetIds = preview.GameCpuSetIds.ToHashSet();
                }
            });
        });
    }

    private async Task Guard(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ServiceRpcException or IOException or TimeoutException)
        {
            _ui.Post(() => LastError = ex.Message);
        }
    }
}
