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

    public static ProfileSummary Summary(string name, bool enabled = true) =>
        new(name, "shipped", $"{name} description", ["cs2.exe"], enabled, true, null);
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
        EventReceived?.Invoke(this, new EventNotification(new ServiceEvent(1, kind, DateTimeOffset.UnixEpoch, profile, kind), status));
    }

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

    public Task<ServiceStatus> SetProfilesAsync(IReadOnlyList<string> profiles, CancellationToken ct = default) => StatusCall("setProfiles");

    public Task<ServiceStatus> PauseAsync(CancellationToken ct = default) => StatusCall("pause", WatchState.Paused);

    public Task<ServiceStatus> ResumeAsync(CancellationToken ct = default) => StatusCall("resume", WatchState.Idle);

    public Task<ServiceStatus> RestoreNowAsync(CancellationToken ct = default) => StatusCall("restoreNow", WatchState.Idle);

    public Task<TopologySnapshot> GetTopologyAsync(CancellationToken ct = default) => Call("getTopology", () => Topology);

    public Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(CancellationToken ct = default) =>
        Call<IReadOnlyList<ProfileSummary>>("listProfiles", () => [.. Profiles]);

    public Task<Profile> GetProfileAsync(string name, CancellationToken ct = default) =>
        Call("getProfile", () => new Profile { Name = name, Executables = ["cs2.exe"] });

    public Task<ProfilePreview> PlanProfileAsync(Profile profile, CancellationToken ct = default) => Call("planProfile", () => Preview);

    public Task<IReadOnlyList<ProfileSummary>> SaveProfileAsync(Profile profile, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<ProfileSummary>> DeleteProfileAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<ActivityPage> GetActivityAsync(long since = 0, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<DiagnosticsResult> ExportDiagnosticsAsync(CancellationToken ct = default) => throw new NotSupportedException();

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
