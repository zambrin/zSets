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
    private long _events;
    private bool _installed;
    private readonly Func<bool>? _serviceInstalled;
    private IReadOnlyList<string>? _pendingAuto;
    private long _autoRequest;

    /// <summary>Creates the store.</summary>
    /// <param name="client">The service client.</param>
    /// <param name="ui">Runs work on the UI thread.</param>
    /// <param name="serviceInstalled">Asks Windows whether the service is registered; null when unknown.</param>
    public AppState(IZSetsClient client, IUiDispatcher ui, Func<bool>? serviceInstalled = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(ui);
        Client = client;
        _ui = ui;
        _serviceInstalled = serviceInstalled;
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

    /// <summary>
    /// The service was never reached and Windows does not know it: not installed (first run). An installed service
    /// that does not answer yet (still starting at sign-in) is not missing.
    /// </summary>
    public bool ServiceMissing => !HasConnected && Connection == ConnectionState.Unreachable && !ServiceInstalled;

    /// <summary>Windows has the service registered (asked when the pipe does not answer).</summary>
    public bool ServiceInstalled
    {
        get => _installed;
        private set
        {
            if (SetProperty(ref _installed, value))
            {
                OnPropertyChanged(nameof(ServiceMissing));
            }
        }
    }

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

    /// <summary>
    /// Raised on the UI thread for every event, after the store took its status: logged ones (sequence above 0) and
    /// the client's own <c>connected</c> one (sequence 0) after each (re)connect.
    /// </summary>
    public event EventHandler<ServiceEvent>? EventArrived;

    /// <summary>Listens to the client and starts its event loop.</summary>
    public void Start()
    {
        Client.ConnectionChanged += (_, state) => _ui.Post(() =>
        {
            if (state == ConnectionState.Connected)
            {
                Hello = Client.Hello;
                HasConnected = true;
            }
            else if (state == ConnectionState.Unreachable && !HasConnected)
            {
                ServiceInstalled = AskInstalled();
            }

            Connection = state;
        });
        Client.EventReceived += (_, n) => _ui.Post(() => OnEvent(n));
        Client.Start();
    }

    /// <summary>Runs work on the UI thread.</summary>
    /// <param name="action">The work.</param>
    public void Post(Action action) => _ui.Post(action);

    /// <summary>Call on the UI thread before sending a command; pass the ticket to <see cref="ApplyStatus"/>.</summary>
    /// <returns>The ticket.</returns>
    public long BeginCommand() => _events;

    /// <summary>
    /// Takes the status a command returned, unless the service pushed an event since the command started: that
    /// status is newer than the reply.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <param name="ticket">From <see cref="BeginCommand"/>.</param>
    public void ApplyStatus(ServiceStatus status, long ticket) => _ui.Post(() =>
    {
        if (_events == ticket)
        {
            SetStatus(status, refreshGame: false);
        }
    });

    /// <summary>Takes a profile list a call returned (<c>saveProfile</c>, <c>deleteProfile</c>) without waiting for the event.</summary>
    /// <param name="profiles">The profiles.</param>
    public void UseProfiles(IReadOnlyList<ProfileSummary> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        _ui.Post(() => Profiles = profiles);
    }

    /// <summary>
    /// Whether the service looks after this profile's game now (its name is in <c>setProfiles</c>), counting a change
    /// that is still on its way.
    /// </summary>
    /// <param name="name">Profile name.</param>
    /// <returns>True when on.</returns>
    public bool IsAuto(string name) => (_pendingAuto ?? Status?.Profiles)?.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false;

    /// <summary>
    /// Turns "Optimize automatically" on or off for a profile. A profile turned on goes first, so the user's latest
    /// choice wins over another profile for the same exe. Changes made before the previous reply arrived build on it,
    /// so none is lost. Call on the UI thread.
    /// </summary>
    /// <param name="name">Profile name.</param>
    /// <param name="on">On or off.</param>
    /// <returns>The service's words when it failed, else null.</returns>
    public async Task<string?> SetAutoAsync(string name, bool on)
    {
        if ((_pendingAuto ?? Status?.Profiles) is not { } current)
        {
            // Without the service's list, sending one would replace every game on auto with this one.
            return "zSets is still connecting to the service. Try again in a moment.";
        }

        if (IsAuto(name) == on)
        {
            return null;
        }

        IReadOnlyList<string> next = on ? [name, .. current] : [.. current.Where(n => !string.Equals(n, name, StringComparison.OrdinalIgnoreCase))];
        _pendingAuto = next;
        var request = ++_autoRequest;
        var ticket = BeginCommand();
        ServiceStatus? reply = null;
        var error = await TryAsync(async c => reply = await c.SetProfilesAsync(next).ConfigureAwait(false)).ConfigureAwait(false);
        var done = new TaskCompletionSource();
        _ui.Post(() =>
        {
            // Only the newest change settles the list: an older reply would undo a newer change.
            if (request == _autoRequest)
            {
                _pendingAuto = null;
                if (reply is not null && _events == ticket)
                {
                    SetStatus(reply, refreshGame: false);
                }

                OnPropertyChanged(nameof(Status));
            }

            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
        return error;
    }

    /// <summary>Runs work on the UI thread and passes on its result or failure (from any thread).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="work">The work; it starts on the UI thread.</param>
    /// <returns>Its result.</returns>
    public Task<T> OnUiAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            Task<T> task;
            try
            {
                task = work();
            }
#pragma warning disable CA1031 // Passed on to the caller, not swallowed.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                result.TrySetException(ex);
                return;
            }

            _ = task.ContinueWith(
                t =>
                {
                    if (t.IsFaulted)
                    {
                        result.TrySetException(t.Exception!.InnerExceptions);
                    }
                    else if (t.IsCanceled)
                    {
                        result.TrySetCanceled();
                    }
                    else
                    {
                        result.TrySetResult(t.Result);
                    }
                },
                TaskScheduler.Default);
        });
        return result.Task;
    }

    /// <summary>Runs a call and turns the errors a call can have into the service's words.</summary>
    /// <param name="call">The call.</param>
    /// <returns>The error message, or null when it worked.</returns>
    public async Task<string?> TryAsync(Func<IZSetsClient, Task> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call(Client).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is ServiceRpcException or IOException or TimeoutException)
        {
            return ex.Message;
        }
    }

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
        _events++;
        var kind = n.Event.Kind;
        var helloChanged = !Equals(Hello, Client.Hello);
        Hello = Client.Hello;
        if (kind == "connected" || helloChanged)
        {
            _ = LoadAsync();
        }
        else if (kind is ServiceEventKinds.ProfilesChanged or ServiceEventKinds.ProfileSaved or ServiceEventKinds.ProfileDeleted)
        {
            _ = ReloadProfilesAsync();
        }

        SetStatus(n.Status, refreshGame: kind is ServiceEventKinds.Applied or "connected");
        EventArrived?.Invoke(this, n.Event);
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

    private bool AskInstalled()
    {
        try
        {
            return _serviceInstalled?.Invoke() ?? false;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task Guard(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
            _ui.Post(() => LastError = null);
        }
        catch (Exception ex) when (ex is ServiceRpcException or IOException or TimeoutException)
        {
            _ui.Post(() => LastError = ex.Message);
        }
    }
}
