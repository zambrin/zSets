using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

/// <summary>Runs posted work right away, like being on the UI thread.</summary>
internal sealed class InlineDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

/// <summary>Holds posted work until <see cref="Drain"/>, to prove nothing touches state off the UI thread.</summary>
internal sealed class QueueDispatcher : IUiDispatcher
{
    private readonly Queue<Action> _queue = new();

    public int Pending => _queue.Count;

    public void Post(Action action) => _queue.Enqueue(action);

    public void Drain()
    {
        while (_queue.TryDequeue(out var action))
        {
            action();
        }
    }
}

internal static class TestData
{
    public static TopologySnapshot I7_14700K() =>
        TopologyJson.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "i7-14700K.json")));

    public static ServiceStatus Status(WatchState state = WatchState.Idle, string? active = null, IReadOnlyList<string>? profiles = null, ProcessSetsStatus? sets = null) =>
        new("1.2.3", state, profiles ?? ["cs2-game-power"], active,
            active is null ? [] : [new ServiceProcess(42, "cs2.exe", 1)],
            active is null ? null : DateTimeOffset.UnixEpoch, 0, "etw", sets);

    public static ProfileSummary Summary(string name, bool enabled = true, string source = "shipped", string exe = "cs2.exe", string? description = null) =>
        new(name, source, description ?? $"{name} description", [exe], enabled, true, null);
}

/// <summary>A scripted <see cref="IZSetsClient"/>: tests raise events and count calls.</summary>
internal sealed class FakeClient : IZSetsClient
{
    public event EventHandler<ConnectionState>? ConnectionChanged;

    public event EventHandler<EventNotification>? EventReceived;

    public ConnectionState State { get; private set; } = ConnectionState.Stopped;

    public HelloResult? Hello { get; set; } = new("1.2.3", 2, ["events", "profiles"]);

    public ServiceStatus? Status { get; set; }

    public bool Started { get; private set; }

    public TopologySnapshot Topology { get; set; } = TestData.I7_14700K();

    public List<ProfileSummary> Profiles { get; } = [TestData.Summary("cs2-game-power")];

    public ProfilePreview Preview { get; set; } = new("plan", 1, [256, 257], [300]);

    public Exception? Fail { get; set; }

    public List<string> Calls { get; } = [];

    public void Start() => Started = true;

    public void Connect(ServiceStatus? status = null)
    {
        Status = status ?? TestData.Status();
        SetState(ConnectionState.Connected);
        Raise("connected", Status);
    }

    public void SetState(ConnectionState state)
    {
        State = state;
        ConnectionChanged?.Invoke(this, state);
    }

    public void Raise(string kind, ServiceStatus status, string? profile = null)
    {
        Status = status;
        var seq = kind is "connected" or "status" ? 0 : 1;
        EventReceived?.Invoke(this, new EventNotification(new ServiceEvent(seq, kind, DateTimeOffset.UnixEpoch, profile, kind), status));
    }

    /// <summary>Pushes an event with the current status.</summary>
    public void Push(ServiceEvent e) => EventReceived?.Invoke(this, new EventNotification(e, Status ?? TestData.Status()));

    /// <summary>Runs inside a call, before it returns: lets a test push an event while a command is in flight.</summary>
    public Action<string>? OnCall { get; set; }

    private Task<T> Call<T>(string name, Func<T> result)
    {
        Calls.Add(name);
        OnCall?.Invoke(name);
        return Fail is { } ex ? Task.FromException<T>(ex) : Task.FromResult(result());
    }

    private Task<ServiceStatus> StatusCall(string name, WatchState? state = null)
    {
        var before = Status ?? TestData.Status();
        return Call(name, () => before with { State = state ?? before.State });
    }

    public Task<ServiceStatus> GetStatusAsync(CancellationToken ct = default) => StatusCall("getStatus");

    public List<IReadOnlyList<string>> SetProfilesCalls { get; } = [];

    /// <summary>When set, setProfiles waits for it: lets a test start a second call while the first is in flight.</summary>
    public TaskCompletionSource? SetProfilesGate { get; set; }

    public async Task<ServiceStatus> SetProfilesAsync(IReadOnlyList<string> profiles, CancellationToken ct = default)
    {
        SetProfilesCalls.Add(profiles);
        var before = Status ?? TestData.Status();
        if (SetProfilesGate is { } gate)
        {
            await gate.Task;
        }

        return await Call("setProfiles", () => before with { Profiles = profiles });
    }

    public Task<ServiceStatus> PauseAsync(CancellationToken ct = default) => StatusCall("pause", WatchState.Paused);

    public Task<ServiceStatus> ResumeAsync(CancellationToken ct = default) => StatusCall("resume", WatchState.Idle);

    public Task<ServiceStatus> RestoreNowAsync(CancellationToken ct = default) => StatusCall("restoreNow", WatchState.Idle);

    public Task<TopologySnapshot> GetTopologyAsync(CancellationToken ct = default) => Call("getTopology", () => Topology);

    public Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(CancellationToken ct = default) =>
        Call<IReadOnlyList<ProfileSummary>>("listProfiles", () => [.. Profiles]);

    /// <summary>Profiles getProfile returns by name; others get a plain CS2 profile.</summary>
    public Dictionary<string, Profile> Stored { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<Profile> Planned { get; } = [];

    public List<Profile> Saved { get; } = [];

    public List<string> Deleted { get; } = [];

    public Task<Profile> GetProfileAsync(string name, CancellationToken ct = default) =>
        Call("getProfile", () => Stored.TryGetValue(name, out var p) ? p : new Profile { Name = name, Executables = ["cs2.exe"] });

    public Task<ProfilePreview> PlanProfileAsync(Profile profile, CancellationToken ct = default)
    {
        Planned.Add(profile);
        return Call("planProfile", () => Preview);
    }

    public Task<IReadOnlyList<ProfileSummary>> SaveProfileAsync(Profile profile, CancellationToken ct = default)
    {
        return Call<IReadOnlyList<ProfileSummary>>("saveProfile", () =>
        {
            Saved.Add(profile);
            Stored[profile.Name] = profile;
            Profiles.RemoveAll(p => p.Name == profile.Name);
            Profiles.Add(new ProfileSummary(profile.Name, "saved", profile.Description, profile.Executables, false, true, null));
            return [.. Profiles];
        });
    }

    public Task<IReadOnlyList<ProfileSummary>> DeleteProfileAsync(string name, CancellationToken ct = default)
    {
        return Call<IReadOnlyList<ProfileSummary>>("deleteProfile", () =>
        {
            Deleted.Add(name);
            Profiles.RemoveAll(p => p.Name == name);
            return [.. Profiles];
        });
    }

    /// <summary>The service's activity log, oldest first.</summary>
    public List<ServiceEvent> Activity { get; } = [];

    public List<long> ActivityCalls { get; } = [];

    public Task<ActivityPage> GetActivityAsync(long since = 0, CancellationToken ct = default)
    {
        ActivityCalls.Add(since);
        return Call("getActivity", () => new ActivityPage([.. Activity.Where(e => e.Seq > since).Take(ActivityLog.PageSize)]));
    }

    public DiagnosticsResult Diagnostics { get; set; } = new("zsets-diag.zip", [1, 2, 3]);

    public Task<DiagnosticsResult> ExportDiagnosticsAsync(CancellationToken ct = default) => Call("exportDiagnostics", () => Diagnostics);

    /// <summary>Logs an event and pushes it, as the service does.</summary>
    public ServiceEvent Log(string kind, string? profile = null, DateTimeOffset? at = null, bool push = true)
    {
        var e = new ServiceEvent((Activity.Count == 0 ? 0 : Activity[^1].Seq) + 1, kind, at ?? DateTimeOffset.UnixEpoch, profile, $"{kind} {profile}".Trim());
        Activity.Add(e);
        if (push)
        {
            var status = Status ?? TestData.Status();
            EventReceived?.Invoke(this, new EventNotification(e, status));
        }

        return e;
    }

    public Task<ServiceStatus> SetProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> PlanProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> RemoveProcessSetAsync(string app, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> EnableProcessSetAsync(string app, bool enabled, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> SavePowerPlanAsync(PowerPlan plan, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> DeletePowerPlanAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> InstallPowerPlanAsync(string name, bool force = false, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> UninstallPowerPlanAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ServiceStatus> ImportPowerPlanAsync(byte[] data, string? name = null, bool installWhole = false, CancellationToken ct = default) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeInstaller : IServiceInstaller
{
    public ServiceInstallOutcome Outcome { get; set; } = ServiceInstallOutcome.Done;

    public string? Message { get; set; }

    public List<IReadOnlyList<string>> Runs { get; } = [];

    public Task<InstallResult> InstallAsync(IReadOnlyList<string> profiles, CancellationToken ct = default)
    {
        Runs.Add(profiles);
        return Task.FromResult(new InstallResult(Outcome, Message));
    }
}

/// <summary>A game library with games set up by the test.</summary>
internal sealed class FakeLibrary : IGameLibrary
{
    public List<SteamGame> Games { get; } = [];

    public Dictionary<string, GameInfo> ByExe { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, IReadOnlyList<string>> Exes { get; } = [];

    public int Finds { get; private set; }

    public int Refreshes { get; private set; }

    public void Refresh() => Refreshes++;

    public IReadOnlyList<SteamGame> InstalledGames() => Games;

    public GameInfo? Find(IReadOnlyList<string> executables)
    {
        Finds++;
        return executables.Select(e => ByExe.GetValueOrDefault(e)).FirstOrDefault(g => g is not null);
    }

    public IReadOnlyList<string> Executables(SteamGame game) => Exes.GetValueOrDefault(game.AppId) ?? [];
}
