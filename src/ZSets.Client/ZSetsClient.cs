using System.IO.Pipes;
using System.Text;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.Client;

/// <summary>Whether the client reaches the service.</summary>
public enum ConnectionState
{
    /// <summary>Not started, or stopped.</summary>
    Stopped,

    /// <summary>Trying to reach the service.</summary>
    Connecting,

    /// <summary>Subscribed to the service's events.</summary>
    Connected,

    /// <summary>The service did not answer; retrying with backoff.</summary>
    Unreachable,
}

/// <summary>
/// Talks to the zSets service over its pipe (ADR-0017). Calls open a short connection each, like the CLI; a background
/// loop keeps one <c>subscribe</c> connection open and raises <see cref="EventReceived"/> for every pushed event. When
/// the pipe closes it retries after 1 s, 2 s, 5 s, then every 10 s, and reads the status again once back.
/// </summary>
public sealed class ZSetsClient : IZSetsClient, IAsyncDisposable
{
    private readonly Func<CancellationToken, Task<Stream>> _connect;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _nextId;

    /// <summary>Creates a client.</summary>
    /// <param name="connect">Opens a connection to the service; <see cref="Pipe"/> for the real one.</param>
    /// <param name="time">Clock for the backoff.</param>
    public ZSetsClient(Func<CancellationToken, Task<Stream>> connect, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(connect);
        _connect = connect;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public event EventHandler<ConnectionState>? ConnectionChanged;

    /// <summary>
    /// Raised for every event the service pushes, and with a synthetic one (kind <c>connected</c>) after each
    /// (re)connect. A service older than protocol v2 gives a synthetic <c>status</c> event every 5 s instead.
    /// </summary>
    public event EventHandler<EventNotification>? EventReceived;

    /// <summary>Whether the service is reachable now.</summary>
    public ConnectionState State { get; private set; } = ConnectionState.Stopped;

    /// <summary>What <c>hello</c> answered on the last connect, or null.</summary>
    public HelloResult? Hello { get; private set; }

    /// <summary>The newest status, or null before the first connect.</summary>
    public ServiceStatus? Status { get; private set; }

    /// <summary>A connection factory for the real pipe, <c>\\.\pipe\zSets</c>.</summary>
    /// <param name="name">Pipe name (tests use their own).</param>
    /// <param name="timeout">How long to wait for a free pipe instance.</param>
    /// <returns>The factory.</returns>
    public static Func<CancellationToken, Task<Stream>> Pipe(string name = ServiceRpc.PipeName, TimeSpan? timeout = null) =>
        async ct =>
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(timeout ?? TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        };

    /// <summary>Wait before reconnect attempt <paramref name="attempt"/> (0-based): 1 s, 2 s, 5 s, then 10 s.</summary>
    /// <param name="attempt">How many attempts failed in a row, minus one.</param>
    /// <returns>The wait.</returns>
    public static TimeSpan Backoff(int attempt) => attempt switch
    {
        <= 0 => TimeSpan.FromSeconds(1),
        1 => TimeSpan.FromSeconds(2),
        2 => TimeSpan.FromSeconds(5),
        _ => TimeSpan.FromSeconds(10),
    };

    /// <summary>Starts the event loop; calls work without it.</summary>
    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _stop.Dispose();
        SetState(ConnectionState.Stopped);
    }

    /// <summary>Reads the status.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> GetStatusAsync(CancellationToken ct = default) => V1Async(id => ServiceRpc.Request(id, "getStatus"), ct);

    /// <summary>Replaces the enabled profiles.</summary>
    /// <param name="profiles">Names, in priority order.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> SetProfilesAsync(IReadOnlyList<string> profiles, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.Request(id, "setProfiles", profiles), ct);

    /// <summary>Pauses: undoes everything until resumed.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> PauseAsync(CancellationToken ct = default) => V1Async(id => ServiceRpc.Request(id, "pause"), ct);

    /// <summary>Resumes.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> ResumeAsync(CancellationToken ct = default) => V1Async(id => ServiceRpc.Request(id, "resume"), ct);

    /// <summary>Undoes the running session now, without the sticky pause.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> RestoreNowAsync(CancellationToken ct = default) => V2Async<ServiceStatus>(id => ServiceRpc.RequestV2(id, "restoreNow"), ct);

    /// <summary>The CPU as the service read it.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The snapshot.</returns>
    public Task<TopologySnapshot> GetTopologyAsync(CancellationToken ct = default) => V2Async<TopologySnapshot>(id => ServiceRpc.RequestV2(id, "getTopology"), ct);

    /// <summary>Shipped and saved profiles.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list.</returns>
    public Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(CancellationToken ct = default) =>
        V2Async<IReadOnlyList<ProfileSummary>>(id => ServiceRpc.RequestV2(id, "listProfiles"), ct);

    /// <summary>Loads a profile.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The profile.</returns>
    public Task<Profile> GetProfileAsync(string name, CancellationToken ct = default) => V2Async<Profile>(id => ServiceRpc.RequestV2(id, "getProfile", name: name), ct);

    /// <summary>Dry run of a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The preview.</returns>
    public Task<ProfilePreview> PlanProfileAsync(Profile profile, CancellationToken ct = default) =>
        V2Async<ProfilePreview>(id => ServiceRpc.RequestV2(id, "planProfile", profile: profile), ct);

    /// <summary>Saves a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list after the save.</returns>
    public Task<IReadOnlyList<ProfileSummary>> SaveProfileAsync(Profile profile, CancellationToken ct = default) =>
        V2Async<IReadOnlyList<ProfileSummary>>(id => ServiceRpc.RequestV2(id, "saveProfile", profile: profile), ct);

    /// <summary>Deletes a saved profile.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list after the delete.</returns>
    public Task<IReadOnlyList<ProfileSummary>> DeleteProfileAsync(string name, CancellationToken ct = default) =>
        V2Async<IReadOnlyList<ProfileSummary>>(id => ServiceRpc.RequestV2(id, "deleteProfile", name: name), ct);

    /// <summary>Events after a sequence number.</summary>
    /// <param name="since">The newest event the caller has, 0 for all.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The events.</returns>
    public Task<ActivityPage> GetActivityAsync(long since = 0, CancellationToken ct = default) =>
        V2Async<ActivityPage>(id => ServiceRpc.RequestV2(id, "getActivity", since: since), ct);

    /// <summary>The service's diagnostics zip.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The zip.</returns>
    public Task<DiagnosticsResult> ExportDiagnosticsAsync(CancellationToken ct = default) =>
        V2Async<DiagnosticsResult>(id => ServiceRpc.RequestV2(id, "exportDiagnostics"), ct);

    /// <summary>Adds or replaces a Process Sets rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> SetProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.ProcessSetRequest(id, "setProcessSet", rule: rule), ct);

    /// <summary>Dry run of a Process Sets rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status with the preview.</returns>
    public Task<ServiceStatus> PlanProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.ProcessSetRequest(id, "planProcessSet", rule: rule), ct);

    /// <summary>Removes a Process Sets rule.</summary>
    /// <param name="app">The rule's app.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> RemoveProcessSetAsync(string app, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.ProcessSetRequest(id, "removeProcessSet", app: app), ct);

    /// <summary>Turns a Process Sets rule on or off.</summary>
    /// <param name="app">The rule's app.</param>
    /// <param name="enabled">On or off.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> EnableProcessSetAsync(string app, bool enabled, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.ProcessSetRequest(id, "enableProcessSet", app: app, enabled: enabled), ct);

    /// <summary>Saves a zSets power plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> SavePowerPlanAsync(PowerPlan plan, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.PowerPlanRequest(id, "savePowerPlan", plan: plan), ct);

    /// <summary>Deletes a saved zSets power plan.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> DeletePowerPlanAsync(string name, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.PowerPlanRequest(id, "deletePowerPlan", name: name), ct);

    /// <summary>Installs a zSets power plan into Windows.</summary>
    /// <param name="name">Name.</param>
    /// <param name="force">Overwrite changes made outside zSets.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> InstallPowerPlanAsync(string name, bool force = false, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.PowerPlanRequest(id, "installPowerPlan", name: name, force: force), ct);

    /// <summary>Removes an installed plan from Windows.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    public Task<ServiceStatus> UninstallPowerPlanAsync(string name, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.PowerPlanRequest(id, "uninstallPowerPlan", name: name), ct);

    /// <summary>Reads a <c>.pow</c> file, or installs it whole.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="name">Name for the plan, or null.</param>
    /// <param name="installWhole">Install the whole file into Windows.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status with the import report.</returns>
    public Task<ServiceStatus> ImportPowerPlanAsync(byte[] data, string? name = null, bool installWhole = false, CancellationToken ct = default) =>
        V1Async(id => ServiceRpc.ImportRequest(id, data, name, installWhole), ct);

    private async Task<ServiceStatus> V1Async(Func<int, string> request, CancellationToken ct)
    {
        var status = ServiceRpc.ReadResponse(await SendAsync(request(Interlocked.Increment(ref _nextId)), ct).ConfigureAwait(false));
        Status = status;
        return status;
    }

    private async Task<T> V2Async<T>(Func<int, string> request, CancellationToken ct)
    {
        var result = ServiceRpc.ReadResult<T>(await SendAsync(request(Interlocked.Increment(ref _nextId)), ct).ConfigureAwait(false));
        if (result is ServiceStatus status)
        {
            Status = status;
        }

        return result;
    }

    private async Task<string?> SendAsync(string request, CancellationToken ct)
    {
        Stream stream;
        try
        {
            stream = await _connect(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            throw new ServiceRpcException("The zSets service is not running or not reachable.", ex);
        }

        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            try
            {
                await writer.WriteLineAsync(request.AsMemory(), ct).ConfigureAwait(false);
                return await reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                throw new ServiceRpcException("The zSets service closed the connection.", ex);
            }
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            SetState(failures == 0 ? ConnectionState.Connecting : ConnectionState.Unreachable);
            try
            {
                HelloResult? hello;
                try
                {
                    hello = await V2Async<HelloResult>(id => ServiceRpc.RequestV2(id, "hello", client: "zSets app"), ct).ConfigureAwait(false);
                }
                catch (ServiceRpcException ex) when (ex.Code == ServiceRpc.MethodNotFound)
                {
                    hello = null;
                }

                if (hello is null)
                {
                    await PollV1Async(() => failures = 0, ct).ConfigureAwait(false);
                }
                else
                {
                    Hello = hello;
                    await SubscribeAsync(() => failures = 0, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Any failure (pipe busy, access denied, a bad line) means: try again after the backoff.
            }

            SetState(ConnectionState.Unreachable);
            try
            {
                await Task.Delay(Backoff(failures++), _time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>A service older than protocol v2 has no events: read its status every few seconds instead.</summary>
    private async Task PollV1Async(Action connected, CancellationToken ct)
    {
        var status = await GetStatusAsync(ct).ConfigureAwait(false);
        Hello = new HelloResult(status.Version, 1, []);
        connected();
        SetState(ConnectionState.Connected);
        while (true)
        {
            Raise(new EventNotification(new ServiceEvent(0, "status", _time.GetUtcNow(), null, "The zSets service is older than the app; update it"), status));
            await Task.Delay(TimeSpan.FromSeconds(5), _time, ct).ConfigureAwait(false);
            status = await GetStatusAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task SubscribeAsync(Action connected, CancellationToken ct)
    {
        Stream stream;
        try
        {
            stream = await _connect(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ServiceRpcException("The zSets service is not reachable.", ex);
        }

        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            await writer.WriteLineAsync(ServiceRpc.RequestV2(Interlocked.Increment(ref _nextId), "subscribe").AsMemory(), ct).ConfigureAwait(false);
            var status = ServiceRpc.ReadResult<ServiceStatus>(await reader.ReadLineAsync(ct).ConfigureAwait(false));
            Status = status;
            connected();
            SetState(ConnectionState.Connected);
            Raise(new EventNotification(new ServiceEvent(0, "connected", _time.GetUtcNow(), null, "Connected to the zSets service"), status));
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (ServiceRpc.ReadNotification(line) is { } n)
                {
                    Status = n.Status;
                    Raise(n);
                }
            }
        }
    }

    /// <summary>Calls each handler; one that throws does not stop the others or the loop.</summary>
    private void Raise(EventNotification notification)
    {
        foreach (var handler in EventReceived?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler<EventNotification>)handler)(this, notification);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }
    }

    private void SetState(ConnectionState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        foreach (var handler in ConnectionChanged?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler<ConnectionState>)handler)(this, state);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }
    }
}
